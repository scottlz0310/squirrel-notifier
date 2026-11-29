// <copyright file="InstallConflictDialog.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// MSI 版との併用を案内するダイアログ（#569）。XAML の起動前に終了するため、Windows の TaskDialog を使う.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class InstallConflictDialog
{
    private const string _windowTitle = "Squirrel Notifier";
    private const string _mainInstruction = "MSI 版がインストールされています";
    private const string _content =
        "MSI 版と MSIX 版は併用できないため、この MSIX 版は何も開始せずに終了します。\n\n"
        + "MSIX 版を使う場合は、Windows の「インストールされているアプリ」で MSI 版の「Squirrel Notifier」を"
        + "アンインストールしてから、もう一度起動してください。MSI 版を使い続ける場合は、"
        + "「" + InstallConflictGuard.MsixDisplayName + "」をアンインストールしてください。";

    private const string _openButtonText = "インストールされているアプリを開く";
    private const string _exitButtonText = "終了";
    private const int _openButtonId = 100;
    private const int _exitButtonId = 101;

    // TDF_ALLOW_DIALOG_CANCELLATION | TDF_SIZE_TO_CONTENT
    private const int _flags = 0x0008 | 0x01000000;

    // TD_WARNING_ICON は MAKEINTRESOURCEW(-1)
    private static readonly nint _warningIcon = ushort.MaxValue;

    /// <summary>案内を表示する.</summary>
    /// <returns>「インストールされているアプリを開く」が選ばれた場合は <see langword="true"/>.</returns>
    public static bool AskToOpenInstalledApps()
    {
        var strings = new List<nint>();
        nint Allocate(string value)
        {
            nint pointer = Marshal.StringToHGlobalUni(value);
            strings.Add(pointer);
            return pointer;
        }

        int buttonSize = Marshal.SizeOf<TaskDialogButton>();
        nint buttons = Marshal.AllocHGlobal(buttonSize * 2);
        try
        {
            Marshal.StructureToPtr(new TaskDialogButton { Id = _openButtonId, Text = Allocate(_openButtonText) }, buttons, false);
            Marshal.StructureToPtr(new TaskDialogButton { Id = _exitButtonId, Text = Allocate(_exitButtonText) }, buttons + buttonSize, false);

            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                Flags = _flags,
                WindowTitle = Allocate(_windowTitle),
                MainIcon = _warningIcon,
                MainInstruction = Allocate(_mainInstruction),
                Content = Allocate(_content),
                ButtonCount = 2,
                Buttons = buttons,
                DefaultButton = _openButtonId,
            };

            Marshal.ThrowExceptionForHR(TaskDialogIndirect(in config, out int pressed, nint.Zero, nint.Zero));
            return pressed == _openButtonId;
        }
        finally
        {
            Marshal.FreeHGlobal(buttons);
            foreach (nint pointer in strings)
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
    }

    public static void OpenUri(string uri)
    {
        using Process? process = Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
    }

    // app.manifest の Common-Controls 6.0 への依存が必要
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int TaskDialogIndirect(in TaskDialogConfig config, out int button, nint radioButton, nint verificationChecked);

    // commctrl.h は 1 バイト境界で定義している
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogButton
    {
        public int Id;
        public nint Text;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogConfig
    {
        public uint Size;
        public nint Parent;
        public nint Instance;
        public int Flags;
        public int CommonButtons;
        public nint WindowTitle;
        public nint MainIcon;
        public nint MainInstruction;
        public nint Content;
        public uint ButtonCount;
        public nint Buttons;
        public int DefaultButton;
        public uint RadioButtonCount;
        public nint RadioButtons;
        public int DefaultRadioButton;
        public nint VerificationText;
        public nint ExpandedInformation;
        public nint ExpandedControlText;
        public nint CollapsedControlText;
        public nint FooterIcon;
        public nint Footer;
        public nint Callback;
        public nint CallbackData;
        public uint Width;
    }
}
