// <copyright file="AppShutdownSequence.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// メインウィンドウが閉じた後の、アプリの後始末を順に実行する。各段階を <see cref="ExitDiagnostics"/> に記録するため、
/// どこで止まったかが分かる（#621）。段階が失敗した場合は、後続の段階を実行せずに例外を伝える.
/// </summary>
internal sealed class AppShutdownSequence
{
    private readonly ExitDiagnostics _diagnostics;
    private readonly IReadOnlyList<(string Name, Func<Task> Run)> _steps;

    public AppShutdownSequence(ExitDiagnostics diagnostics, IReadOnlyList<(string Name, Func<Task> Run)> steps)
    {
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _steps = steps ?? throw new ArgumentNullException(nameof(steps));
    }

    /// <summary>同期的な後始末を、段階として渡せる形にする.</summary>
    /// <param name="action">実行する後始末.</param>
    /// <returns>呼び出すと <paramref name="action"/> を実行する段階.</returns>
    public static Func<Task> Synchronous(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return () =>
        {
            action();
            return Task.CompletedTask;
        };
    }

    /// <summary>後始末の各段階を、記録しながら順に実行する.</summary>
    /// <returns>すべての段階が終わったことを表す Task.</returns>
    public async Task RunAsync()
    {
        foreach ((string name, Func<Task> run) in _steps)
        {
            _diagnostics.Stage(ExitDiagnostics.ShutdownLane, $"後始末: {name}");
            await run().ConfigureAwait(false);
        }

        _diagnostics.Complete(ExitDiagnostics.ShutdownLane);
    }
}
