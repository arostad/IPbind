# IPbind

<img src="icons/png/IPbind-256.png" width="180" align="left" alt="IPbind">

One-click Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges.

A compiled .NET WinForms tool that binds a set of static IPv4 addresses onto one chosen LAN interface so you can reach gear that lives on different `/24` subnets, then revert that interface to DHCP with one click.

By default IPbind doesn't add a gateway and sets no DNS, so the added addresses only reach equipment in their own ranges, and your laptop's regular internet connection, like Wi-Fi, keeps working as usual. Most equipment only needs an address on its own subnet. If you're on a LAN that also has internet, turn on **Gateway support** for one address and enter the router's gateway and up to two DNS servers. You can reach the local devices and stay online. The gateway gets a high route metric, so it won't take over internet traffic from your Wi-Fi or office network. IPbind remembers the setting, and Return to DHCP clears it from the interface. DNS is adapter-wide: the DNS servers you enter apply to the whole adapter, including in Keep DHCP mode, and replace the DNS servers DHCP provided until Return to DHCP. "Attach to address" applies only to the gateway.

**Keep DHCP** is on by default. It adds the static addresses alongside the adapter's DHCP address (Windows 10 version 1703 or later). Return to DHCP removes only what IPbind added. Untick it for static addresses only.

At launch, IPbind reminds you to click **Return to DHCP** before you plug into a live network, since leftover static addresses can conflict with devices there. Tick **I’ll click Return to DHCP before I plug into a live network** to continue, or click **Exit IPbind** to close. Tick **Don’t show this again** to stop the reminder.

App created by [Andy Rostad](https://github.com/arostad).  Released under the [MIT License](https://github.com/arostad/IPbind/blob/main/LICENSE).

<br clear="all">

Current version: **2.3.168**

## Download

> **Beta line note (remove when this line is promoted to prod):** the two links below name the prod release for this version, 2.3.168, which does not exist until the Beta line is promoted, so they return 404 today. To try the Beta, use the pre-release: [IPbind Beta 2.3.168b](https://github.com/arostad/IPbind/releases/tag/beta) (installer: [IPbind-Installer-v2.3.168b-beta.exe](https://github.com/arostad/IPbind/releases/download/beta/IPbind-Installer-v2.3.168b-beta.exe)).

### Download installer: [IPbind-Installer-v2.3.168.exe](https://github.com/arostad/IPbind/releases/download/latest/IPbind-Installer-v2.3.168.exe)

The installer is recommended. It installs per-user under LocalAppData. IPbind asks for administrator approval when it starts, because Windows requires it to change adapter settings.

Prefer a single file? Download the portable version: [IPbind-Portable.exe](https://github.com/arostad/IPbind/releases/download/latest/IPbind-Portable.exe)

### Install with winget

```
winget install --id arostad.IPbind -e
```

IPbind updates itself in-app. winget installs the same signed per-user installer as the download above. Package manifest: [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs/tree/master/manifests/a/arostad/IPbind).

## Screenshot

<p align="center">
  <img src="screenshots/ipbind-main.png" alt="IPbind main window in dark mode, with Keep DHCP on, the static IP list, and the console" width="920">
</p>

## Privacy

IPbind does not upload your address list, adapter choices, or anything that identifies your computer. Your configuration stays in your Windows user profile. The only network call is an update check (at launch or from About), which asks for the latest version number. The check goes to a small Cloudflare Worker run by me (ipbind-update-pings.dataspike.workers.dev). If that can't be reached, IPbind asks GitHub for the same version file instead. That check bumps a simple daily update check count by country and region so I can see rough usage; the connection's IP address and user-agent are not stored. Like any web request, your IP address is seen by Cloudflare or GitHub when the connection is made. IPbind itself sends no identifier, and the counter keeps only the country and region. You can turn the automatic check at launch on or off during installation or any time in About ('Check for updates at launch (recommended)'). When it's off, IPbind makes no network calls on its own; updates are checked only when you click Check for updates in About. When an update is available, the file downloads directly from the IPbind GitHub repository. Downloading an update connects only to GitHub and happens only after you choose to update. Binding or reverting addresses is a local `netsh` action on your machine and does not phone home.

