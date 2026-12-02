// <copyright file="UpdateApplyStage.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

namespace SquirrelNotifier.WinUI3.Models;

/// <summary>アプリ内の更新の適用が、どの段階にあるか（#623）.</summary>
internal enum UpdateApplyStage
{
    /// <summary>適用中ではない.</summary>
    Idle,

    /// <summary>適用を始めて、Windows からの最初の進捗の通知を待っている。主にダウンロードの間.</summary>
    Downloading,

    /// <summary>Windows から最初の進捗の通知を受けた。ダウンロードの後の、登録の段階.</summary>
    Registering,
}
