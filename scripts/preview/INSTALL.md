# Install TCLimate AC Developer Preview

You need Windows 11 x64, an account allowed to enable Windows Developer Mode, the [.NET 10 Desktop Runtime for x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), and a TCL Home account with a paired AC.

1. In Windows Settings, search for **Developer Mode** and enable it. Leave Device Portal and device discovery as they are. [Microsoft's Developer Mode guide](https://learn.microsoft.com/en-us/windows/advanced-settings/developer-mode)
2. Extract the entire ZIP to a folder you plan to keep, for example **Documents/TCLimate AC**. Keep the extracted files together while the widget is installed.
3. Run **Install.cmd** from that folder. If you prefer Windows PowerShell, open it in the extracted folder and run:

       Add-AppxPackage -Register (Join-Path (Get-Location) 'AppxManifest.xml') -ForceApplicationShutdown

4. Press **Win+W**, open **Add widgets**, and choose **TCLimate AC**. Reopen the board if the new widget does not appear immediately.
5. Select **Account** on the widget to sign in to TCL Home, then select **Refresh**. You can also open **TCLimate AC** from Start to sign in.

This prebuilt developer preview uses Windows' local package registration. It needs no build tools, certificate, or local server. To uninstall it, open **Settings → Apps → Installed apps**, uninstall **TCLimate AC**, then remove the extracted folder. [Microsoft's loose-file registration guide](https://learn.microsoft.com/en-us/windows/apps/develop/testing/loose-file-registration)
