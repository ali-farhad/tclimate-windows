# Releasing TCLimate AC

## Build a developer preview

Run this from Windows PowerShell with the .NET 10 SDK.

    .\scripts\Build-Release.ps1 -Tag v1.0.1 -PreviewNumber 1

Attach **TCLimate-AC-v1.0.1-preview.1-x64.zip** and its **.sha256** file from **artifacts/** to a GitHub pre-release tagged **v1.0.1-preview.1**. The ZIP contains the prebuilt widget, **Install.cmd**, and [installation instructions](scripts/preview/INSTALL.md). Testers need Windows Developer Mode and the .NET 10 Desktop Runtime for x64. Increment the preview number for each new build of the same base version.

## Build an MSIX

From Windows PowerShell with the .NET 10 SDK installed:

    .\scripts\Build-Release.ps1 -Tag v1.0.1

The build restores locked NuGet dependencies and validates the package with MakeAppx. It writes an unsigned MSIX and SHA-256 checksum to **artifacts/**. For local installation, use the development installer described in the README.

For public distribution, use a code-signing certificate trusted by target devices. With the certificate and its private key imported into **CurrentUser\My**, pass its thumbprint:

    .\scripts\Build-Release.ps1 -Tag v1.0.1 -SigningThumbprint '<certificate thumbprint>'

The certificate subject becomes the MSIX publisher. Keep the same publisher subject and package name across releases so Windows upgrades the existing app. See [Microsoft’s MSIX signing guidance](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide).

## Prepare a GitHub release

1. Update the changelog and pass CI. Create and push the matching **vMAJOR.MINOR.PATCH** tag.
2. Configure the GitHub Actions secrets **MSIX_CERTIFICATE_BASE64** (base64 of the password-protected signing PFX) and **MSIX_CERTIFICATE_PASSWORD**. The certificate chain must be trusted by the Windows runner and the release audience.
3. Run **Draft signed release** from the Actions tab with that tag. It builds the tagged source and attaches the signed MSIX and checksum to a draft release.
4. Install the draft MSIX on Windows 11 x64 with the .NET 10 Desktop Runtime. Verify the widget appears in **Add widgets**, sign-in works, commands reach a paired AC, and upgrades work from the previous signed version when applicable. Publish the draft after those checks.

The development layout and public MSIX use separate publisher identities. Moving to the signed package requires a fresh sign-in.
