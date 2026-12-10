# NovaStream Desktop

A native WPF client for listeners with access to a [NovaStream server](https://github.com/pxlvted/NovaStream), for Windows 10 22H2 and Windows 11 on x64 or ARM64. The client uses the NovaStream API for search, recommendations, favorites, playlists, imports, and playback. It uses the Windows media stack for audio.

## Connect

1. Open **NovaStream Desktop** from Start and enter the server address you received from its owner.
2. Choose **Connect**, then sign in or create an account on that server.

3. Enter the server’s origin, such as `https://music.example.com` or `http://192.168.1.25:3000`. 

## Build the installer

Run [Build-Installer.bat](Build-Installer.bat) to set up missing build dependencies and create an offline MSI in `artifacts/`. An internet connection is needed to download dependencies.

The installer bundles .NET. Sign in again when upgrading from the previous desktop client. Your account, library, and playback state stay on your server.

NovaStream branding is from the server project and is distributed under the [NovaStream Free Non-Commercial License](LICENSE).
