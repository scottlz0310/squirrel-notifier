// <copyright file="ReviewLauncherService.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SquirrelNotifier.WinUI3.Helpers;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

internal sealed class ReviewLauncherService : IReviewLauncherService
{
    // 本体の終了後に出力の EOF を待つ上限。通常の終了では即座に EOF になる.
    private static readonly TimeSpan _outputDrainTimeout = TimeSpan.FromSeconds(5);

    private readonly SettingsService _settingsService;
    private readonly LoggingService _loggingService;
    private readonly IProcessRunner _processRunner;
    private readonly ISessionResumeStore _sessionResumeStore;
    private readonly TimeProvider _timeProvider;
    private readonly LauncherHeadGuard _headGuard;
    private readonly IRunnerEscalationReporter _escalationReporter;
    private readonly INotificationService _notificationService;
    private readonly LauncherWorkingDirectoryResolver _workingDirectoryResolver;
    private readonly SecretMasker _secretMasker;
    private readonly Func<string?> _codexStatuslineServerResolver;
    private readonly object _lock = new();

    private bool _isRunning;
    private bool _cancelRequested;
    private IProcessInstance? _activeProcess;
    private CancellationTokenSource? _activeCts;
    private ReviewEvent? _activeReviewerEvent;

    public event EventHandler? RunCompleted;

    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _isRunning;
            }
        }
    }

    // reviewer の作業領域の片付け（#403）が、実行中の reviewer の領域を消さないために参照する.
    public bool IsReviewerRunningFor(string repository, int prNumber)
    {
        lock (_lock)
        {
            return _activeReviewerEvent is ReviewEvent active
                && active.PrNumber == prNumber
                && string.Equals(active.Repository.Trim(), repository?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    public ReviewLauncherService(
        SettingsService settingsService,
        LoggingService loggingService,
        IProcessRunner? processRunner = null,
        TimeProvider? timeProvider = null,
        LauncherWorkingDirectoryResolver? workingDirectoryResolver = null,
        SecretMasker? secretMasker = null,
        ISessionResumeStore? sessionResumeStore = null,
        IGhApiClient? ghApiClient = null,
        IRunnerEscalationReporter? escalationReporter = null,
        INotificationService? notificationService = null,
        Func<string?>? codexStatuslineServerResolver = null)
    {
        _settingsService = settingsService;
        _loggingService = loggingService;
        _processRunner = processRunner ?? new ProcessRunner();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _headGuard = new LauncherHeadGuard(ghApiClient ?? new GhApiClient());
        _escalationReporter = escalationReporter ?? new RunnerEscalationReporter(settingsService);
        _notificationService = notificationService ?? new NotificationService();
        _workingDirectoryResolver = workingDirectoryResolver ?? new LauncherWorkingDirectoryResolver(settingsService);
        _secretMasker = secretMasker ?? SecretMasker.CreateDefault();
        _sessionResumeStore = sessionResumeStore ?? new SessionResumeStore(settingsService.SettingsDirectory, _timeProvider);
        _codexStatuslineServerResolver = codexStatuslineServerResolver ?? CodexStatuslineProviderReader.ReadConfiguredServer;
    }

    public async Task<LauncherResult> LaunchAsync(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken)
    {
        AgentExecutionSession session = StartSession(reviewEvent, role, cancellationToken);
        return await session.Completion.ConfigureAwait(false);
    }

    // 実行を開始し、イベント購読用のセッションを即座に返す（#143）。
    // 実行結果は session.Completion で待機できる。LaunchAsync はこのメソッドの薄いラッパー.
    public AgentExecutionSession StartSession(ReviewEvent reviewEvent, LauncherRole role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reviewEvent);

        var session = new AgentExecutionSession(_timeProvider);
        CancellationTokenSource cts;

        lock (_lock)
        {
            if (_isRunning)
            {
                session.Complete(AgentExecutionOutcome.Failed, new LauncherResult
                {
                    Success = false,
                    ErrorMessage = "A review action is already running.",
                });
                return session;
            }

            _isRunning = true;
            _cancelRequested = false;
            _activeReviewerEvent = role == LauncherRole.Reviewer ? reviewEvent : null;

            // StartSession 直後（fire-and-forget の RunSessionAsync がプロセスを起動する前）の
            // Cancel() が無視されないよう、CTS はここで生成して _activeCts に公開しておく。
            // Cancel() は同じ lock 内で _activeCts を cancel するため、StartSession が戻った
            // 時点以降のキャンセルは必ず combinedToken（プロセス起動前の
            // ThrowIfCancellationRequested）に届く.
            cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _activeCts = cts;
        }

        // RunSessionAsync は例外をすべて terminal event に変換するため fire-and-forget で安全
        _ = RunSessionAsync(session, reviewEvent, role, cts, cancellationToken);
        return session;
    }

    public void Cancel()
    {
        lock (_lock)
        {
            // Cancel() は内部 CTS だけを cancel し、呼び出し元の cancellationToken には
            // 伝播しない。timeout（内部 CTS の CancelAfter）と区別して terminal event を
            // Cancelled に分類できるよう、手動キャンセルの発生をフラグで記録する.
            _cancelRequested = true;
            _activeCts?.Cancel();
            KillActiveProcess();
        }
    }

    public async Task<LauncherLaunchInfo> GetLaunchInfoAsync(
        ReviewEvent reviewEvent,
        LauncherRole role,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reviewEvent);
        LauncherLaunchPlan plan = await CreateLaunchPlanAsync(reviewEvent, role, cancellationToken).ConfigureAwait(false);
        return new LauncherLaunchInfo(
            BuildEffectiveArguments(plan, reviewEvent),
            _workingDirectoryResolver.Resolve(reviewEvent, role));
    }

    // 起動せずに、実際に LaunchAsync が実行するのと同じスロット選択・引数展開を適用した
    // コマンド文字列を組み立てる（クリップボードコピー用）。コマンドパスは
    // ResolveCommandPath で解決した絶対パスではなく、設定値そのもの（例: "claude"）を使う。
    // ユーザーが自分のターミナルへ貼り付けて実行する用途では、そちらの方が可搬性が高く分かりやすいため。
    public async Task<string> BuildCommandLineAsync(
        ReviewEvent reviewEvent,
        LauncherRole role,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reviewEvent);

        LauncherLaunchPlan plan = await CreateLaunchPlanAsync(reviewEvent, role, cancellationToken).ConfigureAwait(false);
        List<string> args = BuildEffectiveArguments(plan, reviewEvent);

        return CommandLineFormatter.Format(plan.CommandPath, args);
    }

    // 起動・診断・コマンドコピーの引数組み立てを一箇所に集約する。
    // Codex CLI 実行時は、TUI 専用 status_line_provider として登録された MCP サーバーが
    // 非対話 exec でも起動して LLM へ不要なツールを露出するのを防ぐ（#560）.
    private List<string> BuildEffectiveArguments(LauncherLaunchPlan plan, ReviewEvent reviewEvent)
    {
        List<string> args = LauncherArgumentBuilder.BuildArguments(
            plan.ArgumentsTemplate,
            reviewEvent,
            plan.SessionId?.ToString("D"));
        if (plan.NotificationPrompt is string notificationPrompt)
        {
            int promptIndex = plan.OutputFormat == LauncherOutputFormat.CodexJson ? args.Count - 1 : args.IndexOf("-p") + 1;
            args[promptIndex] = notificationPrompt;
        }

        if (CodexStatuslineProviderReader.IsCodexCommand(plan.CommandPath))
        {
            args = CodexStatuslineProviderReader.PrependDisableConfigArgs(args, _codexStatuslineServerResolver());
        }

        return args;
    }

    private async Task RunSessionAsync(AgentExecutionSession session, ReviewEvent reviewEvent, LauncherRole role, CancellationTokenSource cts, CancellationToken cancellationToken)
    {
        await Task.Yield();
        (AgentExecutionOutcome Outcome, LauncherResult Result) completion;
        try
        {
            LauncherLaunchPlan plan = await CreateLaunchPlanAsync(reviewEvent, role, cts.Token).ConfigureAwait(false);
            (string CommandPath, string ArgumentsTemplate, string ResumeArgumentsTemplate, string PresetId) initialSlot = ResolveLauncherSlot(_settingsService.Settings, role);
            bool monitored = _settingsService.Settings.SessionResumeEnabled
                && plan.AgentId is not null
                && initialSlot.PresetId != LauncherAgentCatalog.CustomPresetId
                && plan.OutputFormat is LauncherOutputFormat.CodexJson or LauncherOutputFormat.ClaudeStreamJson or LauncherOutputFormat.AgyStreamJson or LauncherOutputFormat.CopilotJson;
            string? head = monitored ? await _headGuard.ReadOpenHeadAsync(reviewEvent, cts.Token).ConfigureAwait(false) : null;
            var recovery = new LauncherRecoveryPolicy();
            bool conflictRecoveryAttempted = false;
            while (true)
            {
                cts.Token.ThrowIfCancellationRequested();
                LauncherAttemptResult attempt = await RunAttemptAsync(session, reviewEvent, role, plan, monitored, cts.Token).ConfigureAwait(false);
                if (!conflictRecoveryAttempted
                    && monitored
                    && role == LauncherRole.Reviewer
                    && plan.IsResume
                    && plan.AgentId == "codex"
                    && plan.SessionId is Guid conflictedSessionId
                    && attempt.Outcome == AgentExecutionOutcome.Failed
                    && attempt.Timeout == LauncherWatchdogTimeout.None
                    && attempt.Result.ExitCode is not null and not 0
                    && attempt.ResumeEntryRemoved
                    && LauncherSessionConflictPolicy.IsStartupConflict(attempt.Result.Stdout, attempt.Result.Stderr, conflictedSessionId))
                {
                    await _headGuard.VerifyAsync(reviewEvent, head!, cts.Token).ConfigureAwait(false);
                    if (!_settingsService.Settings.SessionResumeEnabled || initialSlot != ResolveLauncherSlot(_settingsService.Settings, role))
                    {
                        throw new InvalidOperationException("実行中に launcher 設定が変わったため、競合後の新規起動を停止しました。");
                    }

                    conflictRecoveryAttempted = true;
                    plan = plan with { ArgumentsTemplate = initialSlot.ArgumentsTemplate, SessionId = null, IsResume = false, ResumeUnavailableReason = null };
                    const string message = "セッションの起動競合を検出しました。別のプロセスが開いている可能性があるため、同じレビューを新規セッションで一度だけ起動し直します。";
                    await LogAsync(message).ConfigureAwait(false);
                    session.PublishStdout(message);
                    continue;
                }

                if (attempt.Timeout is not (LauncherWatchdogTimeout.NoProgress or LauncherWatchdogTimeout.Tool)
                    || attempt.Outcome != AgentExecutionOutcome.TimedOut
                    || attempt.SessionId is not Guid sessionId
                    || recovery.OnFailure(attempt.Timeout) != LauncherRecoveryAction.Resume)
                {
                    if (attempt.Outcome == AgentExecutionOutcome.TimedOut
                        && attempt.Timeout is LauncherWatchdogTimeout.NoProgress or LauncherWatchdogTimeout.Tool)
                    {
                        if (!_settingsService.Settings.SessionResumeEnabled || initialSlot != ResolveLauncherSlot(_settingsService.Settings, role))
                        {
                            throw new InvalidOperationException("実行中に launcher 設定が変わったため、回復失敗の通知を停止しました。");
                        }

                        await NotifyRecoveryFailureAsync(session, reviewEvent, role, head!, attempt.Result, cts.Token).ConfigureAwait(false);
                    }

                    completion = (attempt.Outcome, attempt.Result);
                    break;
                }

                await _headGuard.VerifyAsync(reviewEvent, head!, cts.Token).ConfigureAwait(false);
                if (!_settingsService.Settings.SessionResumeEnabled || initialSlot != ResolveLauncherSlot(_settingsService.Settings, role))
                {
                    throw new InvalidOperationException("実行中に launcher 設定が変わったため、自動再開を停止しました。");
                }

                string resumeTemplate = initialSlot.ResumeArgumentsTemplate;
                if (plan.OutputFormat == LauncherOutputFormat.AgyStreamJson)
                {
                    resumeTemplate = resumeTemplate.Replace("--print-timeout 30m", "--print-timeout 0", StringComparison.Ordinal);
                }

                plan = plan with { ArgumentsTemplate = resumeTemplate, SessionId = sessionId, IsResume = true, ResumeUnavailableReason = null };
                session.PublishStdout("無応答を検知したため、同じセッションを再開します。");
            }
        }
        catch (OperationCanceledException)
        {
            completion = (AgentExecutionOutcome.Cancelled, new LauncherResult { Success = false, ErrorMessage = "Process cancelled by user." });
        }
        catch (Exception ex)
        {
            completion = (AgentExecutionOutcome.Failed, new LauncherResult { Success = false, ErrorMessage = ex.Message });
        }

        // 完了を受け取った側が直後に次を起動できるように、実行中の状態を戻してから完了を通知する
        lock (_lock)
        {
            _activeCts?.Dispose();
            _activeCts = null;
            _activeReviewerEvent = null;
            _isRunning = false;
        }

        session.Complete(completion.Outcome, completion.Result);
        RunCompleted?.Invoke(this, EventArgs.Empty);
    }

    private async Task NotifyRecoveryFailureAsync(AgentExecutionSession session, ReviewEvent reviewEvent, LauncherRole role, string head, LauncherResult originalResult, CancellationToken cancellationToken)
    {
        string message;
        try
        {
            await _headGuard.VerifyAsync(reviewEvent, head, cancellationToken).ConfigureAwait(false);
            (string CommandPath, string ArgumentsTemplate, string ResumeArgumentsTemplate, string PresetId) slot = ResolveLauncherSlot(_settingsService.Settings, LauncherRole.Reviewed);
            LauncherLaunchPlan notification = await CreateLaunchPlanAsync(reviewEvent, LauncherRole.Reviewed, cancellationToken).ConfigureAwait(false);
            bool supported = _settingsService.Settings.SessionResumeEnabled
                && slot.PresetId != LauncherAgentCatalog.CustomPresetId
                && notification.IsResume && notification.SessionId is Guid id && id != Guid.Empty
                && notification.OutputFormat is LauncherOutputFormat.CodexJson or LauncherOutputFormat.ClaudeStreamJson or LauncherOutputFormat.AgyStreamJson or LauncherOutputFormat.CopilotJson;
            if (supported)
            {
                await _headGuard.VerifyAsync(reviewEvent, head, cancellationToken).ConfigureAwait(false);
                if (slot != ResolveLauncherSlot(_settingsService.Settings, LauncherRole.Reviewed) || !_settingsService.Settings.SessionResumeEnabled)
                {
                    throw new InvalidOperationException("通知前に reviewed launcher 設定が変わりました。");
                }

                string prompt = $"ランナー通知: {reviewEvent.Repository}#{reviewEvent.PrNumber} HEAD {head} の {role} は無応答からの回復に失敗しました。現在の状態と手動確認が必要な旨を利用者へ報告してください。この通知による実装・レビュー・マージ操作は行わないでください。";
                notification = notification with { NotificationPrompt = prompt };
                session.PublishStdout("既存の実装側セッションへ回復失敗を通知します。");
                LauncherAttemptResult delivery = await RunAttemptAsync(session, reviewEvent, LauncherRole.Reviewed, notification, monitored: true, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (delivery.Outcome == AgentExecutionOutcome.Succeeded)
                {
                    originalResult.ErrorMessage += " 既存の実装側セッションへ回復失敗を通知しました。";
                    return;
                }
            }

            await _headGuard.VerifyAsync(reviewEvent, head, cancellationToken).ConfigureAwait(false);
            message = await _escalationReporter.ReportAsync(reviewEvent, head, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            message = $"回復失敗の通知を停止しました: {ProcessOutputSummarizer.Summarize(ex.Message, _secretMasker)}";
        }

        cancellationToken.ThrowIfCancellationRequested();
        originalResult.ErrorMessage += " " + message;
        session.PublishStderr(message);
        _notificationService.NotifyRunnerEscalation($"{reviewEvent.Repository}#{reviewEvent.PrNumber}: {message}");
    }

    private async Task<LauncherAttemptResult> RunAttemptAsync(AgentExecutionSession session, ReviewEvent reviewEvent, LauncherRole role, LauncherLaunchPlan plan, bool monitored, CancellationToken cancellationToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        LauncherWatchdog? watchdog = null;
        LauncherWatchdogTimeout timeout = LauncherWatchdogTimeout.None;
        Task? stdoutTask = null;
        Task? stderrTask = null;
        var stdoutLines = new List<string>();
        var stderrLines = new List<string>();
        ReviewerOutputRecorder? recorder = null;
        var parsedSessionId = new ParsedSessionIdCapture();
        bool processStarted = false;
        AgentExecutionOutcome outcome;
        LauncherResult result;

        try
        {
            await LogAsync($"User requested review execution for PR: {reviewEvent.Repository}#{reviewEvent.PrNumber} (role={role})").ConfigureAwait(false);

            AppSettings settings = _settingsService.Settings;
            int timeoutMs = settings.LauncherTimeoutMs;

            // CTS 自体は StartSession が生成済み（開始前キャンセルのレース対策）。
            // timeout の起点はここ（設定読み取り後）から.
            cts.CancelAfter(timeoutMs);
            CancellationToken combinedToken = cts.Token;

            if (monitored)
            {
                cts.CancelAfter(Timeout.InfiniteTimeSpan);
            }

            if (plan.ResumeUnavailableReason is SessionResumeUnavailableReason unavailableReason)
            {
                await LogAsync(SessionResumeMessageFormatter.BuildUnavailable(unavailableReason)).ConfigureAwait(false);
            }

            if (plan.IsResume && plan.SessionId is Guid resumedSessionId)
            {
                string resumedMessage = SessionResumeMessageFormatter.BuildApplied(resumedSessionId);
                await LogAsync(resumedMessage).ConfigureAwait(false);
                session.PublishStdout(resumedMessage);
            }

            string commandPath = plan.CommandPath;
            string resolvedPath = SettingsService.ResolveCommandPath(commandPath);
            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                throw new InvalidOperationException("Launcher command path is empty or invalid.");
            }

            string workingDirectory = plan.WorkingDirectory ?? _workingDirectoryResolver.Resolve(reviewEvent, role);

            // .cmd / .bat シムの cmd.exe ラップと引数の安全な受け渡しは共通 factory に委ねる（#186）
            List<string> args = BuildEffectiveArguments(plan, reviewEvent);

            ProcessStartInfo psi = AgentProcessStartInfoFactory.Create(resolvedPath, args);
            psi.WorkingDirectory = workingDirectory;
            if (role == LauncherRole.Reviewer)
            {
                string scratchDirectory = ReviewerWorkspaceLayout.GetWorkspaceDirectory(
                    ReviewerWorkspaceLayout.GetScratchRoot(_settingsService.SettingsDirectory),
                    reviewEvent.Repository,
                    reviewEvent.PrNumber);
                foreach ((string name, string value) in ReviewerWorkspaceLayout.BuildEnvironment(scratchDirectory))
                {
                    psi.Environment[name] = value;
                }
            }

            // Latin1 はバイト値を 1 文字 1 バイトで保存するため、行に分割したうえで実際の
            // エンコーディングを行ごとに判定できる。.cmd / .bat 経路では cmd.exe 自身の
            // メッセージ（OEM コードページ）とエージェント本体の出力（UTF-8）が 1 本の
            // ハンドルに混在するため、単一のエンコーディング指定では一方が必ず化ける（#231）。
            // 復元は ProcessOutputDecoder が行う.
            psi.StandardOutputEncoding = System.Text.Encoding.Latin1;
            psi.StandardErrorEncoding = System.Text.Encoding.Latin1;

            string executableKind = Path.GetExtension(resolvedPath).ToUpperInvariant() switch
            {
                ".CMD" => "cmd",
                ".BAT" => "bat",
                ".PS1" => "powershell-script",
                _ => "native",
            };
            await LogAsync(
                $"Launching: {commandPath} with safe arguments. WorkingDirectory={workingDirectory}; ResolvedExecutable={resolvedPath}; ExecutableKind={executableKind}")
                .ConfigureAwait(false);

            lock (_lock)
            {
                combinedToken.ThrowIfCancellationRequested();

                _activeProcess = _processRunner.Start(psi);
                processStarted = true;
            }

            // codex exec 等の非対話モードは、プロンプトを引数で受け取っても stdin の EOF を
            // 待って停止することがあるため、標準入力を即座に閉じて EOF を通知する.
            _activeProcess.StandardInput.Close();
            if (monitored)
            {
                watchdog = new LauncherWatchdog(_timeProvider, TimeSpan.FromMilliseconds(timeoutMs), TimeSpan.FromSeconds(600), TimeSpan.FromMinutes(30), reason =>
                {
                    timeout = reason;
                    cts.Cancel();
                });
            }

            // 実行中の逐次配信（#143）: 終了後一括の ReadToEndAsync ではなく行単位で読み取り、
            // stdout / stderr の各ストリーム内の順序を維持したままセッションへ流す。
            // WaitForExitAsync と並行して読み進めることでパイプ詰まりによる deadlock も回避する.
            if (role == LauncherRole.Reviewer)
            {
                recorder = await TryOpenOutputRecorderAsync(reviewEvent, plan).ConfigureAwait(false);
            }

            // recorder は、下記の pump を finally で完了まで待ってから破棄する（CA2025 の指摘する破棄前の完了は保証済み）。
#pragma warning disable CA2025
            stdoutTask = PumpStdoutAsync(
                _activeProcess.StandardOutput,
                stdoutLines,
                session,
                plan.OutputFormat,
                parsedSessionId,
                watchdog is null ? null : line => watchdog.Observe(line, plan.OutputFormat),
                recorder,
                combinedToken);
            stderrTask = PumpStderrAsync(_activeProcess.StandardError, stderrLines, session, recorder, combinedToken);
#pragma warning restore CA2025

            await _activeProcess.WaitForExitAsync(combinedToken).ConfigureAwait(false);

            // 実行の完了は本体の終了で決まる。残りの読み取りは無応答でも時間切れでもないため、監視を止める。
            watchdog?.Dispose();
            cts.CancelAfter(Timeout.InfiniteTimeSpan);
            await DrainOutputAsync(stdoutTask, stderrTask, session, recorder, cts).ConfigureAwait(false);

            string stdout = string.Join('\n', stdoutLines);
            string stderr = string.Join('\n', stderrLines);

            int exitCode = _activeProcess.ExitCode;
            recorder?.WriteNote($"プロセスが終了しました。ExitCode={exitCode}");

            await LogAsync($"Review process finished. ExitCode={exitCode}; WorkingDirectory={workingDirectory}").ConfigureAwait(false);
            if (exitCode != 0 && !string.IsNullOrWhiteSpace(stderr))
            {
                await LogAsync($"Review process stderr summary: {ProcessOutputSummarizer.Summarize(stderr, _secretMasker)}").ConfigureAwait(false);
            }

            string errorMessage = exitCode == 0
                ? string.Empty
                : BuildProcessFailureMessage(plan, exitCode, stdout, stderr);
            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                await LogAsync($"Review process failure: {errorMessage}").ConfigureAwait(false);
            }

            outcome = exitCode == 0 ? AgentExecutionOutcome.Succeeded : AgentExecutionOutcome.Failed;
            result = new LauncherResult
            {
                Success = exitCode == 0,
                ExitCode = exitCode,
                Stdout = stdout,
                Stderr = stderr,
                ErrorMessage = errorMessage,
            };
            return await CompleteSessionAsync(
                reviewEvent,
                role,
                plan,
                parsedSessionId,
                outcome,
                result,
                processStarted,
                timeout).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            bool cancelledByUser;
            lock (_lock)
            {
                // 呼び出し元トークン経由（cancellationToken）と Cancel() 経由（_cancelRequested）の
                // どちらも user-cancel。どちらでもなければ内部 CTS の CancelAfter による timeout.
                cancelledByUser = cancellationToken.IsCancellationRequested || _cancelRequested;
            }

            string reason = cancelledByUser ? "cancelled by user" : "timed out";
            await LogAsync($"Review process was {reason}.").ConfigureAwait(false);
            recorder?.WriteNote($"Review process was {reason}. Watchdog={timeout}");

            KillActiveProcess();
            if (timeout is LauncherWatchdogTimeout.NoProgress or LauncherWatchdogTimeout.Tool && _activeProcess is not null)
            {
                await _activeProcess.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }

            await WaitForPumpsAsync(stdoutTask, stderrTask).ConfigureAwait(false);

            outcome = cancelledByUser ? AgentExecutionOutcome.Cancelled : AgentExecutionOutcome.TimedOut;
            result = new LauncherResult
            {
                Success = false,
                ErrorMessage = $"Review process was {reason}.",
            };
            return await CompleteSessionAsync(
                reviewEvent,
                role,
                plan,
                parsedSessionId,
                outcome,
                result,
                processStarted,
                timeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await LogAsync($"Failed to run review process: {ex.Message}").ConfigureAwait(false);
            recorder?.WriteNote($"Failed to run review process: {ex.Message}");

            KillActiveProcess();

            await WaitForPumpsAsync(stdoutTask, stderrTask).ConfigureAwait(false);

            outcome = AgentExecutionOutcome.Failed;
            result = new LauncherResult
            {
                Success = false,
                ErrorMessage = ex.Message,
            };
            return await CompleteSessionAsync(
                reviewEvent,
                role,
                plan,
                parsedSessionId,
                outcome,
                result,
                processStarted,
                timeout).ConfigureAwait(false);
        }
        finally
        {
            cts.Cancel();
            await WaitForPumpsAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            if (recorder?.FailureMessage is string recordFailure)
            {
                await LogAsync($"Reviewer output recording stopped: {_secretMasker.Mask(recordFailure)}").ConfigureAwait(false);
            }

            recorder?.Dispose();
            watchdog?.Dispose();
            cts.Dispose();
            lock (_lock)
            {
                _activeProcess?.Dispose();
                _activeProcess = null;
            }
        }
    }

    private async Task<LauncherAttemptResult> CompleteSessionAsync(
        ReviewEvent reviewEvent,
        LauncherRole role,
        LauncherLaunchPlan? plan,
        ParsedSessionIdCapture parsedSessionId,
        AgentExecutionOutcome outcome,
        LauncherResult result,
        bool processStarted,
        LauncherWatchdogTimeout timeout)
    {
        bool resumeEntryRemoved = false;
        try
        {
            await LogParsedSessionIdFailureAsync(plan, parsedSessionId, processStarted).ConfigureAwait(false);
            resumeEntryRemoved = await PersistSessionStateAsync(
                reviewEvent,
                role,
                plan,
                parsedSessionId,
                outcome,
                processStarted).ConfigureAwait(false);
            if (resumeEntryRemoved)
            {
                string message = SessionResumeMessageFormatter.BuildFailure();
                await LogAsync(message).ConfigureAwait(false);
                result.ResumeFailureMessage = message;
            }
        }
        catch (Exception ex)
        {
            resumeEntryRemoved = false;
            string message = $"セッション resume 情報の保存または破棄に失敗しました: {ex.Message}";
            await LogAsync(message).ConfigureAwait(false);
            outcome = AgentExecutionOutcome.Failed;
            result.Success = false;
            result.ErrorMessage = message;
        }

        return new LauncherAttemptResult(outcome, result, plan?.SessionId ?? parsedSessionId.SessionId, timeout, resumeEntryRemoved);
    }

    private sealed record LauncherAttemptResult(AgentExecutionOutcome Outcome, LauncherResult Result, Guid? SessionId, LauncherWatchdogTimeout Timeout, bool ResumeEntryRemoved);

    private async Task<LauncherLaunchPlan> CreateLaunchPlanAsync(
        ReviewEvent reviewEvent,
        LauncherRole role,
        CancellationToken cancellationToken)
    {
        AppSettings settings = _settingsService.Settings;
        (string commandPath, string argumentsTemplate, string resumeArgumentsTemplate, string presetId)
            = ResolveLauncherSlot(settings, role);
        LauncherOutputFormat outputFormat = LauncherAgentCatalog.ResolveOutputFormat(
            commandPath,
            argumentsTemplate,
            role);

        if (!settings.SessionResumeEnabled)
        {
            return new LauncherLaunchPlan(
                commandPath,
                argumentsTemplate,
                null,
                null,
                null,
                SessionIdSupply.None,
                outputFormat,
                false,
                null);
        }

        LauncherSessionResumeCapability capability = LauncherSessionResumePolicy.Evaluate(
            commandPath,
            argumentsTemplate,
            resumeArgumentsTemplate,
            presetId,
            role);
        if (!capability.IsSupported)
        {
            return new LauncherLaunchPlan(
                commandPath,
                argumentsTemplate,
                null,
                null,
                null,
                SessionIdSupply.None,
                outputFormat,
                false,
                SessionResumeUnavailableReason.UnsupportedPreset);
        }

        if (presetId != LauncherAgentCatalog.CustomPresetId && capability.OutputFormat == LauncherOutputFormat.AgyStreamJson)
        {
            argumentsTemplate = argumentsTemplate.Replace("--print-timeout 30m", "--print-timeout 0", StringComparison.Ordinal);
            resumeArgumentsTemplate = resumeArgumentsTemplate.Replace("--print-timeout 30m", "--print-timeout 0", StringComparison.Ordinal);
        }

        string workingDirectory = _workingDirectoryResolver.Resolve(reviewEvent, role);
        SessionResumeLookupResult lookup = await _sessionResumeStore.TryGetAsync(
            reviewEvent,
            role,
            capability.AgentId!,
            workingDirectory,
            cancellationToken).ConfigureAwait(false);

        if (lookup.Status == SessionResumeLookupStatus.Found
            && lookup.Entry is not null
            && lookup.Entry.SessionId != Guid.Empty)
        {
            return new LauncherLaunchPlan(
                commandPath,
                resumeArgumentsTemplate,
                capability.AgentId,
                workingDirectory,
                lookup.Entry.SessionId,
                capability.SessionIdSupply,
                capability.OutputFormat,
                true,
                null);
        }

        Guid? sessionId = capability.SessionIdSupply == SessionIdSupply.ClientAssigned
            ? Guid.NewGuid()
            : null;
        string newSessionTemplate = AppendArgumentTemplates(
            argumentsTemplate,
            sessionId is not null ? capability.NewSessionArgumentsTemplate : string.Empty);
        return new LauncherLaunchPlan(
            commandPath,
            newSessionTemplate,
            capability.AgentId,
            workingDirectory,
            sessionId,
            capability.SessionIdSupply,
            capability.OutputFormat,
            false,
            MapUnavailableReason(lookup.Status));
    }

    private async Task LogParsedSessionIdFailureAsync(
        LauncherLaunchPlan? plan,
        ParsedSessionIdCapture parsedSessionId,
        bool processStarted)
    {
        if (plan is null
            || !processStarted
            || plan.IsResume
            || plan.SessionIdSupply != SessionIdSupply.ParsedFromOutput
            || parsedSessionId.SessionId is not null)
        {
            return;
        }

        string reason = parsedSessionId.FailureReason ?? "構造化出力に session ID がありません";
        await LogAsync($"セッション ID を抽出できませんでした（{reason}）。次回は新規セッションで起動します。").ConfigureAwait(false);
    }

    private async Task<bool> PersistSessionStateAsync(
        ReviewEvent reviewEvent,
        LauncherRole role,
        LauncherLaunchPlan? plan,
        ParsedSessionIdCapture parsedSessionId,
        AgentExecutionOutcome outcome,
        bool processStarted)
    {
        if (plan is null || plan.AgentId is null)
        {
            return false;
        }

        if (outcome == AgentExecutionOutcome.Failed)
        {
            if (plan.IsResume && plan.NotificationPrompt is null)
            {
                await _sessionResumeStore.RemoveAsync(
                    reviewEvent,
                    role,
                    plan.AgentId,
                    CancellationToken.None).ConfigureAwait(false);
                return true;
            }

            return false;
        }

        Guid? sessionId = plan.SessionId;
        if (!plan.IsResume && plan.SessionIdSupply == SessionIdSupply.ParsedFromOutput)
        {
            sessionId = parsedSessionId.SessionId;
        }

        if (sessionId is not Guid parsedOrAssignedSessionId)
        {
            return false;
        }

        if (!processStarted || plan.WorkingDirectory is null)
        {
            return false;
        }

        if (outcome is AgentExecutionOutcome.Succeeded
            or AgentExecutionOutcome.Cancelled
            or AgentExecutionOutcome.TimedOut)
        {
            await _sessionResumeStore.SaveAsync(
                reviewEvent,
                role,
                plan.AgentId,
                plan.WorkingDirectory,
                parsedOrAssignedSessionId,
                CancellationToken.None).ConfigureAwait(false);
        }

        return false;
    }

    private static SessionResumeUnavailableReason MapUnavailableReason(SessionResumeLookupStatus status)
        => status switch
        {
            SessionResumeLookupStatus.NotFound => SessionResumeUnavailableReason.NotFound,
            SessionResumeLookupStatus.Expired => SessionResumeUnavailableReason.Expired,
            SessionResumeLookupStatus.WorkingDirectoryMismatch => SessionResumeUnavailableReason.WorkingDirectoryMismatch,
            _ => throw new InvalidOperationException($"新規 session 起動へ遷移できない lookup status です: {status}"),
        };

    private static string AppendArgumentTemplates(string baseTemplate, string additionalTemplate)
    {
        if (string.IsNullOrWhiteSpace(baseTemplate))
        {
            return additionalTemplate;
        }

        if (string.IsNullOrWhiteSpace(additionalTemplate))
        {
            return baseTemplate;
        }

        return $"{baseTemplate} {additionalTemplate}";
    }

    // 本体が終了しても、子孫プロセスが出力パイプの書き込み側を継承して残ると EOF が届かない（#566）。
    // 本体が書いた出力はこの時点でパイプにあるため、上限まで読んで打ち切り、打ち切ったことを残す.
    private async Task DrainOutputAsync(
        Task stdoutTask,
        Task stderrTask,
        AgentExecutionSession session,
        ReviewerOutputRecorder? recorder,
        CancellationTokenSource readCancellation)
    {
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask)
                .WaitAsync(_outputDrainTimeout, _timeProvider, readCancellation.Token)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            string openStreams = string.Join(
                ", ",
                new[] { stdoutTask.IsCompleted ? null : "stdout", stderrTask.IsCompleted ? null : "stderr" }.OfType<string>());
            await readCancellation.CancelAsync().ConfigureAwait(false);
            await WaitForPumpsAsync(stdoutTask, stderrTask).ConfigureAwait(false);

            string message = $"プロセスは終了しましたが、出力が {_outputDrainTimeout.TotalSeconds:0} 秒以内に閉じなかったため、読み取りを打ち切りました。子孫プロセスが出力を保持している可能性があります。未クローズ: {openStreams}";
            recorder?.WriteNote(message);
            await LogAsync(message).ConfigureAwait(false);
            session.PublishStdout(message);
        }
    }

    private static async Task PumpStdoutAsync(
        StreamReader reader,
        List<string> lines,
        AgentExecutionSession session,
        LauncherOutputFormat outputFormat,
        ParsedSessionIdCapture parsedSessionId,
        Action<string>? observeOutput,
        ReviewerOutputRecorder? recorder,
        CancellationToken cancellationToken)
    {
        var copilotExtractor = new CopilotJsonEventExtractor();
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is string rawLine)
        {
            // reader は Latin1 で開かれている。パース前に実際のエンコーディングへ復元する（#231）。
            // ただし先頭の UTF-8 BOM により StreamReader が UTF-8 へ切り替わった場合は既にデコード済み（#252）
            bool isLatin1 = reader.CurrentEncoding.CodePage == Encoding.Latin1.CodePage;
            string line = isLatin1 ? ProcessOutputDecoder.Decode(rawLine) : rawLine;
            recorder?.WriteStdout(line);
            observeOutput?.Invoke(line);
            if (outputFormat == LauncherOutputFormat.CopilotJson)
            {
                string? text = copilotExtractor.Extract(line);
                if (!string.IsNullOrEmpty(text))
                {
                    lines.Add(text);
                    session.PublishStdout(text);
                }

                continue;
            }

            lines.Add(line);

            if (ProgressEventParser.TryParse(line, out AgentProgressEvent? progress))
            {
                session.PublishProgress(progress!);
            }
            else if (ClaudeStreamJsonEventExtractor.TryExtract(line, out ClaudeStreamJsonExtraction? extraction))
            {
                // Claude の stream-json イベント（#187）。tool_result 内のマーカーを progress へ、
                // assistant テキストを通常ログへ展開する。プリセット設定には依存せず行の形で判別する.
                foreach (AgentProgressEvent extractedProgress in extraction!.ProgressEvents)
                {
                    session.PublishProgress(extractedProgress);
                }

                foreach (string logLine in extraction.LogLines)
                {
                    session.PublishStdout(logLine);
                }
            }
            else if (outputFormat == LauncherOutputFormat.CodexJson
                && CodexJsonEventExtractor.TryExtract(line, out CodexJsonExtraction? codexExtraction))
            {
                PublishStructuredOutput(session, parsedSessionId, codexExtraction!.LogLines, codexExtraction.SessionId, codexExtraction.SessionIdFailureReason);
            }
            else if (outputFormat == LauncherOutputFormat.AgyStreamJson
                && AgyStreamJsonEventExtractor.TryExtract(line, out AgyStreamJsonExtraction? agyExtraction))
            {
                PublishStructuredOutput(session, parsedSessionId, agyExtraction!.LogLines, agyExtraction.SessionId, agyExtraction.SessionIdFailureReason);
            }
            else
            {
                // マーカー不一致・malformed JSON・未知 schemaVersion は通常ログとして流す（#143 AC）
                session.PublishStdout(line);
            }
        }
    }

    private static void PublishStructuredOutput(
        AgentExecutionSession session,
        ParsedSessionIdCapture parsedSessionId,
        IReadOnlyList<string> logLines,
        Guid? sessionId,
        string? sessionIdFailureReason)
    {
        parsedSessionId.Accept(sessionId, sessionIdFailureReason);
        foreach (string logLine in logLines)
        {
            session.PublishStdout(logLine);
        }
    }

    private static async Task PumpStderrAsync(StreamReader reader, List<string> lines, AgentExecutionSession session, ReviewerOutputRecorder? recorder, CancellationToken cancellationToken)
    {
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is string rawLine)
        {
            // reader は Latin1 で開かれている。cmd.exe の失敗メッセージはここで復元される（#231）。
            // ただし先頭の UTF-8 BOM により StreamReader が UTF-8 へ切り替わった場合は既にデコード済み（#252）
            bool isLatin1 = reader.CurrentEncoding.CodePage == Encoding.Latin1.CodePage;
            string line = isLatin1 ? ProcessOutputDecoder.Decode(rawLine) : rawLine;
            lines.Add(line);
            recorder?.WriteStderr(line);
            session.PublishStderr(line);
        }
    }

    // reviewer の生の出力を記録するファイルを開く。記録は調査用の副経路なので、保存先の整理や
    // ファイルの作成に失敗してもレビューは止めず、失敗を winui3.log に残して記録なしで続行する.
    private async Task<ReviewerOutputRecorder?> TryOpenOutputRecorderAsync(ReviewEvent reviewEvent, LauncherLaunchPlan plan)
    {
        if (!_settingsService.Settings.ReviewerOutputCaptureEnabled)
        {
            return null;
        }

        try
        {
            string root = ReviewerOutputLayout.GetRoot(_settingsService.SettingsDirectory);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            (int deleted, int failed) = ReviewerOutputRecorder.Prune(root, now);
            if (deleted > 0 || failed > 0)
            {
                await LogAsync($"Pruned reviewer output files. Deleted={deleted}; Failed={failed}; Root={root}").ConfigureAwait(false);
            }

            string path = ReviewerOutputLayout.GetFilePath(root, reviewEvent.Repository, reviewEvent.PrNumber, now);
            string header = $"Squirrel reviewer output. Repository={reviewEvent.Repository}; Pr={reviewEvent.PrNumber}; Agent={plan.AgentId ?? "(custom)"}; Resume={plan.IsResume}; SessionId={plan.SessionId?.ToString("D") ?? "(none)"}";
            ReviewerOutputRecorder recorder = ReviewerOutputRecorder.Open(path, header, _secretMasker, _timeProvider);
            await LogAsync($"Recording reviewer output to: {path}").ConfigureAwait(false);
            return recorder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await LogAsync($"Reviewer output recording is disabled for this run: {_secretMasker.Mask(ex.Message)}").ConfigureAwait(false);
            return null;
        }
    }

    // キャンセル・タイムアウト・例外時に reader task を残存させないための後始末。
    // プロセス kill / トークンキャンセルに伴う読み取り側の例外は正常な終了経路として扱う.
    private static async Task WaitForPumpsAsync(Task? stdoutTask, Task? stderrTask)
    {
        foreach (Task? pump in new[] { stdoutTask, stderrTask })
        {
            if (pump == null)
            {
                continue;
            }

            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    // スロットはユーザーが押したアクションのロールだけで決まる（#127）
    private static (string CommandPath, string ArgumentsTemplate, string ResumeArgumentsTemplate, string PresetId)
        ResolveLauncherSlot(AppSettings settings, LauncherRole role)
    {
        return role == LauncherRole.Reviewer
            ? (
                settings.ReviewerLauncherCommandPath,
                settings.ReviewerLauncherArguments,
                settings.ReviewerLauncherResumeArguments,
                settings.ReviewerLauncherPresetId)
            : (
                settings.ReviewedLauncherCommandPath,
                settings.ReviewedLauncherArguments,
                settings.ReviewedLauncherResumeArguments,
                settings.ReviewedLauncherPresetId);
    }

    private sealed record LauncherLaunchPlan(
        string CommandPath,
        string ArgumentsTemplate,
        string? AgentId,
        string? WorkingDirectory,
        Guid? SessionId,
        SessionIdSupply SessionIdSupply,
        LauncherOutputFormat OutputFormat,
        bool IsResume,
        SessionResumeUnavailableReason? ResumeUnavailableReason,
        string? NotificationPrompt = null);

    private sealed class ParsedSessionIdCapture
    {
        public Guid? SessionId { get; private set; }

        public string? FailureReason { get; private set; }

        public void Accept(Guid? sessionId, string? failureReason)
        {
            if (sessionId is Guid value && value != Guid.Empty)
            {
                SessionId ??= value;
            }

            if (FailureReason is null && !string.IsNullOrWhiteSpace(failureReason))
            {
                FailureReason = failureReason;
            }
        }
    }

    private void KillActiveProcess()
    {
        if (_activeProcess != null)
        {
            try
            {
                _activeProcess.Kill(entireProcessTree: true);
            }
            catch (Exception logEx)
            {
                // Ignore process kill errors
                _ = LogAsync($"Failed to kill process tree: {logEx.Message}");
            }
        }
    }

    private async Task LogAsync(string message)
    {
        await _loggingService.WriteAsync(message).ConfigureAwait(false);
    }

    private string BuildProcessFailureMessage(LauncherLaunchPlan plan, int exitCode, string stdout, string stderr)
    {
        if (plan.IsResume && plan.AgentId == "codex" && plan.SessionId is Guid sessionId
            && LauncherSessionConflictPolicy.IsStartupConflict(stdout, stderr, sessionId))
        {
            return "セッションの起動競合で再開できませんでした。別のプロセスがこのセッションを開いたままの可能性があります。";
        }

        string detail = ProcessOutputSummarizer.Summarize(stderr, _secretMasker);

        // skill 呼び出しのプレフィックスは CLI ごとに異なる（codex は $、他は /。#395）ため、skill 名だけで判定する
        bool usesReviewSkill = plan.ArgumentsTemplate.Contains("thread-owl-pr-reviewer", StringComparison.Ordinal)
            || plan.ArgumentsTemplate.Contains("review-raven-thread-owl-cycle", StringComparison.Ordinal);
        string skillHint = usesReviewSkill
            ? " skill が未配布、または CLI が skill 呼び出しに未対応の可能性があります。Mcp-Docker の skill 配布と CLI の対応状況を確認してください。"
            : string.Empty;
        string detailText = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" stderr: {detail}";

        return $"エージェントが終了コード {exitCode} で終了しました。{skillHint}{detailText}";
    }
}
