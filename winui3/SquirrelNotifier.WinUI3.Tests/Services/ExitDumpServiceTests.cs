// <copyright file="ExitDumpServiceTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Services;

public sealed class ExitDumpServiceTests : IDisposable
{
    private readonly string _logDirectory = Path.Combine(Path.GetTempPath(), $"snd-{Guid.NewGuid():N}");

    private string DumpDirectory => Path.Combine(_logDirectory, "dumps");

    public void Dispose()
    {
        if (Directory.Exists(_logDirectory))
        {
            Directory.Delete(_logDirectory, recursive: true);
        }
    }

    [Fact]
    public void Capture_ShouldSaveTheDumpUnderTheLogDirectory()
    {
        ExitDumpService service = Create(path => File.WriteAllBytes(path, new byte[2 * 1024 * 1024]));

        string result = service.Capture();

        string file = Directory.GetFiles(DumpDirectory).Should().ContainSingle().Which;
        Path.GetFileName(file).Should().MatchRegex(@"^exit-hang-\d{14}\.dmp$");
        result.Should().Be($"ダンプを保存しました: {file}（2 MB）");
    }

    [Fact]
    public void Capture_ShouldRemoveOlderDumpsAndKeepOtherFiles()
    {
        _ = Directory.CreateDirectory(DumpDirectory);
        foreach (string name in new[]
        {
            "exit-hang-20260101000000.dmp",
            "exit-hang-20260102000000.dmp",
            "exit-hang-external-20260101000000.dmp",
            "exit-hang-external-20260102000000.dmp",
            "note.txt",
        })
        {
            File.WriteAllText(Path.Combine(DumpDirectory, name), "x");
        }

        _ = Create(path => File.WriteAllText(path, "new")).Capture();

        // 外部の監視のダンプは、数えず消さない
        string?[] names = Directory.GetFiles(DumpDirectory).Select(Path.GetFileName).ToArray();
        names.Should().HaveCount(ExitDumpService.RetainedDumps + 3);
        names.Should().Contain("exit-hang-20260102000000.dmp").And.Contain("note.txt")
            .And.Contain("exit-hang-external-20260101000000.dmp").And.Contain("exit-hang-external-20260102000000.dmp")
            .And.NotContain("exit-hang-20260101000000.dmp");
    }

    [Fact]
    public void Capture_ShouldKeepExistingDumpsWhenWritingFails()
    {
        _ = Directory.CreateDirectory(DumpDirectory);
        string[] existing = ["exit-hang-20260101000000.dmp", "exit-hang-20260102000000.dmp"];
        foreach (string name in existing)
        {
            File.WriteAllText(Path.Combine(DumpDirectory, name), "x");
        }

        Action act = () => Create(path => throw new IOException("容量不足")).Capture();

        act.Should().Throw<IOException>();
        Directory.GetFiles(DumpDirectory).Select(Path.GetFileName).Should().BeEquivalentTo(existing);
    }

    [Fact]
    public void Capture_ShouldNotWriteTheDumpNameUntilTheDumpIsComplete()
    {
        string? written = null;

        _ = Create(path =>
        {
            written = path;
            File.WriteAllText(path, "new");
        }).Capture();

        written.Should().NotEndWith(".dmp");
        File.Exists(written).Should().BeFalse();
    }

    [Fact]
    public void Capture_ShouldRemoveAPartialDumpLeftByAnInterruptedCapture()
    {
        _ = Directory.CreateDirectory(DumpDirectory);
        string leftover = Path.Combine(DumpDirectory, "exit-hang-20260101000000.dmp.partial");
        File.WriteAllText(leftover, "partial");

        _ = Create(path => File.WriteAllText(path, "new")).Capture();

        File.Exists(leftover).Should().BeFalse();
    }

    [Fact]
    public void Capture_ShouldNotLeaveAPartialDumpWhenWritingFails()
    {
        ExitDumpService service = Create(path =>
        {
            File.WriteAllText(path, "partial");
            throw new IOException("書き込みに失敗");
        });

        Action act = () => service.Capture();

        act.Should().Throw<IOException>().WithMessage("書き込みに失敗");
        Directory.GetFiles(DumpDirectory).Should().BeEmpty();
    }

    [Fact]
    public void WriteProcess_ShouldWriteAMinidumpOfARunningProcess()
    {
        _ = Directory.CreateDirectory(_logDirectory);
        string path = Path.Combine(_logDirectory, "child.dmp");
        using Process child = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        try
        {
            ExitDumpService.WriteProcess(child, path);
        }
        finally
        {
            child.Kill();
        }

        using FileStream file = File.OpenRead(path);
        byte[] signature = new byte[4];
        file.ReadExactly(signature);
        signature.Should().Equal("MDMP"u8.ToArray());
    }

    private ExitDumpService Create(Action<string> writeDump)
        => new(_logDirectory, TimeProvider.System, writeDump);
}
