// <copyright file="MsiProductQuery.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>MSI 版が現在の利用者に導入されているかを Windows Installer に問い合わせる（#569）.</summary>
internal static class MsiProductQuery
{
    /// <summary>winui3/SquirrelNotifier.Installer/Package.wxs の UpgradeCode.</summary>
    internal const string UpgradeCode = "{F7E8D9C0-B1A2-4C3D-8E5F-9A7B6C4D3E2F}";

    private const uint _errorSuccess = 0;
    private const uint _errorNoMoreItems = 259;

    // INSTALLSTATE_INVALIDARG と INSTALLSTATE_DEFAULT
    private const int _installStateInvalidArgument = -2;
    private const int _installStateDefault = 5;

    // 製品コードは波括弧付きの GUID（38 文字）と終端文字
    private const int _productCodeBufferLength = 39;

    public static bool IsInstalled() => IsInstalled(EnumerateRelatedProduct, MsiQueryProductState);

    internal static bool IsInstalled(
        Func<string, uint, (uint Result, string ProductCode)> enumerateRelatedProduct,
        Func<string, int> queryProductState)
    {
        for (uint index = 0; ; index++)
        {
            (uint result, string productCode) = enumerateRelatedProduct(UpgradeCode, index);
            if (result == _errorNoMoreItems)
            {
                return false;
            }

            if (result != _errorSuccess)
            {
                throw new InvalidOperationException($"MSI 版の有無を確認できませんでした（MsiEnumRelatedProducts: {result}）。");
            }

            // 列挙には広告登録だけの製品も含まれるため、現在の利用者に導入済みの製品だけを数える
            int state = queryProductState(productCode);
            if (state == _installStateInvalidArgument)
            {
                throw new InvalidOperationException($"MSI 版の状態を確認できませんでした（MsiQueryProductState: {state}）。");
            }

            if (state == _installStateDefault)
            {
                return true;
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private static (uint Result, string ProductCode) EnumerateRelatedProduct(string upgradeCode, uint index)
    {
        char[] buffer = new char[_productCodeBufferLength];
        uint result = MsiEnumRelatedProducts(upgradeCode, 0, index, buffer);
        return (result, new string(buffer).TrimEnd('\0'));
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint productIndex, [Out] char[] productCode);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiQueryProductState(string productCode);
}
