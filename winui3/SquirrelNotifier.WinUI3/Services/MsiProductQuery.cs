// <copyright file="MsiProductQuery.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>MSI 版の製品が登録されているかを Windows Installer に問い合わせる（#569）.</summary>
internal static class MsiProductQuery
{
    /// <summary>winui3/SquirrelNotifier.Installer/Package.wxs の UpgradeCode.</summary>
    internal const string UpgradeCode = "{F7E8D9C0-B1A2-4C3D-8E5F-9A7B6C4D3E2F}";

    private const uint _errorSuccess = 0;
    private const uint _errorNoMoreItems = 259;

    // 製品コードは波括弧付きの GUID（38 文字）と終端文字
    private const int _productCodeBufferLength = 39;

    public static bool IsInstalled() => IsInstalled(EnumerateFirstRelatedProduct);

    internal static bool IsInstalled(Func<string, uint> enumerateFirstRelatedProduct)
    {
        uint result = enumerateFirstRelatedProduct(UpgradeCode);
        return result switch
        {
            _errorSuccess => true,
            _errorNoMoreItems => false,
            _ => throw new InvalidOperationException($"MSI 版の有無を確認できませんでした（MsiEnumRelatedProducts: {result}）。"),
        };
    }

    [ExcludeFromCodeCoverage]
    private static uint EnumerateFirstRelatedProduct(string upgradeCode)
        => MsiEnumRelatedProducts(upgradeCode, 0, 0, new char[_productCodeBufferLength]);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint productIndex, [Out] char[] productCode);
}
