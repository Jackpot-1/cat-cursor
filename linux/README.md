# Cat Cursor on Linux

Native Linux companion with the original character artwork and a spring follower
that trails behind the normal mouse pointer. Choose your character, size,
opacity, toy and idle/napping behaviour in the settings window.

## Supported desktops

- **KDE Plasma 6 (Wayland)**: native GTK layer-shell overlay and a temporary KWin
  script that supplies logical cursor coordinates over the local session bus.
  The pet follows outside the settings window, across native Wayland apps and
  outputs, without taking pointer or keyboard focus. No XWayland, root, device
  access, screen recording or remote-desktop permissions are required.
- **X11/Xorg** with compositing enabled: existing GTK/XInput2 backend with
  global click, drag and scroll reactions.
- **Other Wayland compositors (including niri)**: not supported yet. This
  implementation uses KWin's compositor-specific positioning API.

Check your session with `echo "$XDG_SESSION_TYPE"`. The launcher automatically
chooses the appropriate backend.

KDE Wayland provides global pointer **movement**, not global button/scroll
events via its scripting API. Walking/running, direction flips, toys, sitting
and naps use the same animation atlas as X11. Click attacks, their sound
effects, drag and scrolling rolls remain unavailable in the KDE backend.
This is not a custom mouse pointer replacement.

## Install

Download the `linux-desktop` artifact from the GitHub Actions **Linux app**
workflow. Extract the Actions zip. It contains a portable tarball and Debian
package.

### Debian / Ubuntu / Mint / KDE neon

Install the Debian package:

```sh
sudo apt install ./cat-cursor-linux.deb
```

For a portable archive install the dependencies instead:

```sh
sudo apt install python3 python3-gi python3-gi-cairo python3-cairo gir1.2-gtk-3.0 libx11-6 libxi6 pulseaudio-utils
# Needed for KDE Plasma Wayland, including if recommends were skipped:
sudo apt install gir1.2-gtklayershell-0.1
```

### Fedora

```sh
sudo dnf install python3 python3-gobject python3-cairo gtk3 libX11 libXi pulseaudio-utils gtk-layer-shell
```

### Arch

```sh
sudo pacman -S python python-gobject python-cairo gtk3 libx11 libxi libpulse gtk-layer-shell
```

Extract `cat-cursor-linux.tar.gz` and launch:

```sh
tar -xzf cat-cursor-linux.tar.gz
cd cat-cursor-linux
./cat-cursor
```

For the installed Debian package, launch **Cat Cursor** from your applications
menu. Minimize the settings window to leave the companion running, or close it
to quit. The KWin script is loaded only while the app runs and unloaded on
normal exit. If the pet fails to start, run the launcher in a terminal to see
the diagnostic; no KWin restart or manual script installation is needed.

## Building from source

Build the Windows project then run `Cat Cursor.exe --linux-atlas <output-directory>`.
Put the generated manifest and PNG sheets in `linux/assets/` and copy `Sounds/`
into `linux/Sounds/`. The Linux Actions workflow exports the original models
and packages the Linux app automatically.

Artwork is sampled once per animation during the build, so runtime does not
depend on a 3D graphics driver for the pet. The full live 3D editor and
independent throwable yarn are not included. KDE support has automated
cursor-bridge and geometry tests, but requires real Plasma Wayland testing.
