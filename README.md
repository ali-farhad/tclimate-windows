# TCLimate Web

A local React port of [TCLimate](https://github.com/umarz317/TCLimate), the unofficial TCL Home AC controller.

## Run on this computer

```sh
bun install
bun run dev
```

Open the local address Vite prints. Select the region where your TCL Home account was created. For Pakistan, choose **Pakistan / Singapore**. Sign in with your TCL Home email and TCL password. If you normally use Google sign-in, set a TCL password in TCL Home under **Account Security** first.

Pair new air conditioners in the official TCL Home app, then use **Refresh**. **Explore demo** uses sample devices and electricity readings and works without signing in.

```sh
bun run lint
bun run build
bun run preview
```

Both Vite servers include the local API. The built files in `dist` need that API for live controls. Run from a terminal with outbound HTTPS access to TCL and AWS.

## Behavior

The server keeps the login session and temporary AWS credentials in memory. It binds to loopback by default. The browser gets an HTTP-only session cookie. Sign out clears the local session, and restarting the server requires signing in again.

The dashboard polls while visible. Commands are checked against the device state reported by TCL. Controls are limited to supported Split AC models and the settings each unit reports. The seven-day total requires readings for all seven days.

The web port uses polling in place of the native app's MQTT updates. macOS Keychain and Launch at Login are platform-specific.

The port follows the upstream MIT-licensed TCLimate protocol implementation. See [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
