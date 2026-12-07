# TCLimate AC

An unofficial Windows 11 Widgets board controller for air conditioners paired with TCL Home. Press **Win+W** to switch ACs, adjust the temperature, and view room readings and electricity usage.

![TCLimate AC widget preview with a wall-mounted AC and temperature buttons](native-widget/Assets/preview-native.png)

TCLimate connects directly to TCL Home. Windows starts the widget provider when the board needs it.

## Install

You need **Windows 11 x64** with Widgets enabled, the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), internet access, and an AC already paired in TCL Home.

1. Download the x64 package from [GitHub Releases](https://github.com/ali-farhad/tclimate-windows/releases). For the developer-preview ZIP, extract it to a folder you can keep and follow [INSTALL.md](scripts/preview/INSTALL.md). If you downloaded a signed MSIX, open it to install.
2. Press **Win+W → Add widgets** and select **TCLimate AC**. If it is missing immediately after installation, close and reopen the board.
3. Select **Account** on the card to sign in. You can also open **TCLimate AC** from Start. For Pakistan accounts, select **Pakistan / Singapore**. If you use Google to sign in to TCL Home, set a TCL Home password in the official app first.
4. Return to the board and choose **Refresh**. **Settings** includes mode, fan, airflow, Eco, sleep, display, and beep where supported. **Usage** shows daily electricity readings where TCL provides them.

## Compatibility and privacy

The widget enables controls for supported **Split AC** models with readable state. Compatibility varies by model and account region because the widget uses unofficial TCL cloud endpoints. Command confirmation means TCL’s cloud reported the requested state. A blank electricity reading means TCL supplied no data for that day.

Account and device requests go to TCL Home and AWS IoT. Windows encrypts the saved account email, region, and TCL Home password hash in local package data. The widget uses this hash to reconnect. **Account → Sign out** deletes the saved sign-in. The widget includes no analytics.

## Build from source

On Windows 11 x64, install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). With Windows Developer Mode enabled, run this in Windows PowerShell from the repo root.

    .\native-widget\Install.ps1

Pass **-BuildOnly** to build without registering the package. Keep the generated **native-widget/layout** directory while using the local development package. To uninstall it, go to **Settings → Apps → Installed apps** and remove **TCLimate AC**.

See [RELEASING.md](RELEASING.md) for MSIX packaging and GitHub releases, and [CHANGELOG.md](CHANGELOG.md) for version history.

## License

[MIT](LICENSE). TCLimate is an independent project unaffiliated with TCL. The cloud implementation builds on [Umar Afzal’s TCLimate](https://github.com/umarz317/TCLimate) and its upstream TCL Home integration. Windows registration helpers come from [Microsoft’s Windows App SDK Widgets sample](https://github.com/microsoft/WindowsAppSDK-Samples/tree/main/Samples/Widgets). See the [third-party notices](THIRD_PARTY_NOTICES.md).
