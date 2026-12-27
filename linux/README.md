# Cat Cursor for Linux (X11)

The first native Linux edition uses GTK 3, X11 and XInput2. It does not
require Wine, Windows, Direct3D or a runtime shader compiler. The same
procedural characters from the Windows renderer are exported to transparent
RGBA animation sheets during the build. The pet remains independent of the
system cursor and trails behind it across applications.

## Requirements

Use an **X11/Xorg desktop session with a compositor**. Check the session:
```sh
echo "$XDG_SESSION_TYPE"
```
If it prints `wayland`, log out and select an Xorg session at the login screen
where your desktop offers one. Native Wayland global cursor tracking is not
implemented. XWayland alone cannot reliably track the pointer across native
Wayland applications. If compositing is disabled, the app hides the pet rather
than displaying a black rectangle.

### Debian / Ubuntu / Mint
Install the .deb directly, or for the portable archive install:
```sh
sudo apt install python3 python3-gi python3-gi-cairo python3-cairo gir1.2-gtk-3.0 libx11-6 libxi6 pulseaudio-utils
```

### Fedora
```sh
sudo dnf install python3 python3-gobject python3-cairo gtk3 libX11 libXi pulseaudio-utils
```

### Arch
```sh
sudo pacman -S python python-gobject python-cairo gtk3 libx11 libxi libpulse
```

## Run

Download the `linux-x11` artifact from the GitHub Actions **Linux app** workflow.
Extract the portable archive and run `./cat-cursor`, or install the Debian
package with `sudo apt install ./cat-cursor-linux-x11.deb` and open Cat Cursor
from the applications menu. Minimize the settings window to leave the companion
running, or close it to quit.

The app includes the built-in styles, looping toy animations, sit/sleep,
walk/run, click reactions, scrolling rolls, attack sounds, and size, opacity,
toy and nap settings. The real pointer is not replaced. When XInput2 is not
available, movement and held-button detection work but global wheel reactions
are disabled (the settings window indicates this).

This first release does not include the live 3D model editor, independent
throwable yarn, every Windows-specific reaction or native Wayland support.
Artwork is sampled once at build time and mirrored horizontally for the right
direction. At larger sizes there may be some softness from image scaling.
Sounds are optional and use paplay or aplay when available.

To build the artwork on Windows from source, build the Windows project,
then run `Cat Cursor.exe --linux-atlas <output-directory>`. Put the generated
manifest and PNG sheets in `linux/assets/` and copy the repository's
`Sounds/` folder to `linux/Sounds/`. Then launch the app with the instructions
above. The Linux Actions workflow handles those steps automatically.
