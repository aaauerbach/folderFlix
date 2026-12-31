param(
    [string]$Root = (Split-Path -Parent $MyInvocation.MyCommand.Path),
    [string]$RelativeTarget = "FolderFlix.cmd",
    [string]$ShortcutPath = "",
    [string]$IconPath = ""
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

[ComImport, Guid("00021401-0000-0000-C000-000000000046")]
class CFolderFlixShellLink {}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
interface IFolderFlixShellLink {
  void GetPath(System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
  void GetIDList(out IntPtr ppidl);
  void SetIDList(IntPtr pidl);
  void GetDescription(System.Text.StringBuilder pszName, int cch);
  void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
  void GetWorkingDirectory(System.Text.StringBuilder pszDir, int cch);
  void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
  void GetArguments(System.Text.StringBuilder pszArgs, int cch);
  void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
  void GetHotkey(out short pwHotkey);
  void SetHotkey(short wHotkey);
  void GetShowCmd(out int piShowCmd);
  void SetShowCmd(int iShowCmd);
  void GetIconLocation(System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
  void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
  void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
  void Resolve(IntPtr hwnd, uint fFlags);
  void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

public static class FolderFlixShortcut
{
    public static void Create(string lnkPath, string absoluteTarget, string relativeTarget, string workingDirectory, string iconPath, string description)
    {
        var link = (IFolderFlixShellLink)new CFolderFlixShellLink();
        link.SetDescription(description);
        link.SetPath(absoluteTarget);
        link.SetRelativePath(relativeTarget, 0);
        link.SetWorkingDirectory(workingDirectory);
        link.SetShowCmd(0);
        if (!string.IsNullOrWhiteSpace(iconPath) && System.IO.File.Exists(iconPath))
            link.SetIconLocation(iconPath, 0);
        ((IPersistFile)link).Save(lnkPath, true);
    }
}
"@

$target = Join-Path $Root $RelativeTarget
if ([string]::IsNullOrWhiteSpace($ShortcutPath)) {
    $ShortcutPath = Join-Path $Root "FolderFlix.lnk"
}
if ([string]::IsNullOrWhiteSpace($IconPath)) {
    $publishedIcon = Join-Path $Root "dist\FolderFlix\FolderFlix.exe"
    $localIcon = Join-Path $Root "FolderFlix.exe"
    $assetIcon = Join-Path $Root "src\FolderFlix\Assets\folderflix.ico"
    if (Test-Path $publishedIcon) { $IconPath = $publishedIcon }
    elseif (Test-Path $localIcon) { $IconPath = $localIcon }
    else { $IconPath = $assetIcon }
}

if (-not (Test-Path $target)) {
    throw "Não encontrei o destino do atalho em $target"
}

[FolderFlixShortcut]::Create(
    $ShortcutPath,
    $target,
    $RelativeTarget,
    $Root,
    $IconPath,
    "FolderFlix"
)

Write-Host "Atalho criado em $ShortcutPath"
