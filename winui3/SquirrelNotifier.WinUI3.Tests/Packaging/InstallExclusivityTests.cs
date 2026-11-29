// <copyright file="InstallExclusivityTests.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using SquirrelNotifier.WinUI3.Services;
using Xunit;

namespace SquirrelNotifier.WinUI3.Tests.Packaging;

/// <summary>
/// MSI 版と MSIX 版の排他（#569）が依存する値を、定義ファイルとコードの間で固定する.
/// </summary>
public class InstallExclusivityTests
{
    private static readonly XNamespace _foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace _wix = "http://wixtoolset.org/schemas/v4/wxs";
    private static readonly XNamespace _assembly = "urn:schemas-microsoft-com:asm.v1";

    private readonly XElement _installer = Load("Package.wxs").Element(_wix + "Package")!;

    [Fact]
    public void Installer_ShouldLookForDataFolderOfManifestPackage()
    {
        XElement identity = Load("AppxManifest.xml").Element(_foundation + "Identity")!;
        string familyName = $"{identity.Attribute("Name")!.Value}_{PublisherId(identity.Attribute("Publisher")!.Value)}";

        XElement property = _installer.Elements(_wix + "Property").Single(element => (string?)element.Attribute("Id") == "MSIXPACKAGEFOUND");

        property.Element(_wix + "DirectorySearch")!.Attribute("Path")!.Value
            .Should().Be($@"[LocalAppDataFolder]Packages\{familyName}");
    }

    [Fact]
    public void Installer_ShouldBlockOnlyNewInstallationWhenPackageExists()
    {
        // 導入済みの MSI の更新・修復・削除は、MSIX 版があっても妨げない
        _installer.Elements(_wix + "Launch").Single().Attribute("Condition")!.Value
            .Should().Be("Installed OR WIX_UPGRADE_DETECTED OR NOT MSIXPACKAGEFOUND");
    }

    [Fact]
    public void Installer_ShouldKeepUpgradeCodeKnownToApplication()
    {
        $"{{{_installer.Attribute("UpgradeCode")!.Value}}}".Should().Be(MsiProductQuery.UpgradeCode);
    }

    [Fact]
    public void PackageDisplayName_ShouldDistinguishMsixFromMsi()
    {
        // 「インストールされているアプリ」で見分けられるよう、MSIX 版の表示名は MSI の製品名と変える
        XElement package = Load("AppxManifest.xml");
        IEnumerable<string> displayNames = package.Descendants()
            .SelectMany(element => element.Attributes("DisplayName").Select(attribute => attribute.Value)
                .Concat(element.Name.LocalName == "DisplayName" ? [element.Value] : []));

        displayNames.Should().HaveCount(3).And.OnlyContain(name => name == InstallConflictGuard.MsixDisplayName);
        _installer.Attribute("Name")!.Value.Should().NotBe(InstallConflictGuard.MsixDisplayName);
        _installer.Elements(_wix + "Launch").Single().Attribute("Message")!.Value
            .Should().Contain($"「{InstallConflictGuard.MsixDisplayName}」");
    }

    [Fact]
    public void ApplicationManifest_ShouldDependOnCommonControlsForTaskDialog()
    {
        Load("app.manifest").Descendants(_assembly + "assemblyIdentity")
            .Where(element => (string?)element.Attribute("name") == "Microsoft.Windows.Common-Controls")
            .Select(element => (string?)element.Attribute("version"))
            .Should().Equal("6.0.0.0");
    }

    private static XElement Load(string fileName)
        => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Packaging", fileName)).Root!;

    // パッケージファミリ名の発行者部分: 発行者名（UTF-16LE）の SHA-256 の先頭 64 ビットを、
    // 末尾に 0 を補った 65 ビットとして 5 ビットずつ 13 文字にする
    private static string PublisherId(string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        ulong bits = BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.Unicode.GetBytes(publisher)));
        char[] characters = new char[13];
        for (int index = 0; index < 12; index++)
        {
            characters[index] = alphabet[(int)((bits >> (59 - (5 * index))) & 31)];
        }

        characters[12] = alphabet[(int)((bits << 1) & 31)];
        return new string(characters);
    }
}
