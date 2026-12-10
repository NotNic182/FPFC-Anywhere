# FPFC Anywhere

Free cam for Beat Saber 1.47.0 on PC (1.46.0 and 1.45.3 work too). Normally FPFC drops you in the floor and stops working when a song starts. This keeps it working the whole song, including when you're spectating in multiplayer.

It only changes your desktop view, so nobody else in the lobby needs it. The game's own view isn't drawn while the free cam is on, so fps is about the same as vanilla, and there are settings to push it a lot higher.


<img width="300" height="169" alt="IMG_7755" src="https://github.com/user-attachments/assets/a2642e2a-c6fb-449d-bf62-71f57d05e430" />

## Install

Needs Beat Saber 1.47.0, 1.46.0 or 1.45.3. Steam, Meta and BSManager copies all work.

Grab the zip from releases, right-click it and pick Extract All, then run `Install.cmd` from the new folder. It finds your game by itself. If you've got more than one copy it lists them by name and version, so renamed BSManager copies are easy to spot, and you type the number of the one you want. If you've installed it before, it goes back into the same copy without asking, or into your new BSManager instance if you've downloaded one for a newer game version, and your settings come along. Then launch that copy with FPFC on, it tells you how. `Uninstall.cmd` takes it back out.

A game update takes the mod back out, so just run `Install.cmd` again after one.

## Controls

- WASD to fly
- Mouse to look
- Space and Ctrl for up and down
- Shift to go faster
- G toggles the free cam
- R puts it back at the start (on the solo pause menu this also restarts the song)
- Esc opens the menu while spectating

## Using the menu

Hit Esc while spectating and it takes you to the menu. Aim with the mouse, left click to press stuff, Esc again puts you back where you were. Doesn't work while you're playing a song.

## Scoreboard

In multiplayer there's a live scoreboard in the top left with everyone's name and score, plus how far behind first place they are. An F means they failed. Other players never see it, but it'll be on stream if you're capturing the game window.

If it's in the way of your webcam or an overlay, `scoreboard_corner` in the settings file moves it to another corner and `scoreboard_scale` makes it bigger or smaller.

## Tournament points

If you run tournaments you can show each player's overall points next to their song score. It's off unless you set it up.

1. Make a Google Sheet with player names in column A and points in column B. The names have to match the in-game names, capitals don't matter.
2. Click Share and set it to "Anyone with the link".
3. Copy the link from the address bar and paste it after `points_url =` in `UserData/FpfcAnywhere.ini`.

Setting it up for someone else? Save the link in a text file called `points-link.txt` next to `Install.cmd` before you send them the folder. `Install.cmd` fills it in for them, so they never have to open the settings file.

Whoever keeps score just edits the sheet and the board picks it up during the next multiplayer song. You can keep one row per player, or add a new row every round and it adds them up. `15000`, `15,000` and `15k` all work.

The mod only reads that one link, and only while a multiplayer song is on. Nothing gets sent to the other players. Leave `points_url` empty and the points column is gone. Any https link that returns `name,points` lines works too, or a file on your PC.

## Settings

The first launch makes `UserData/FpfcAnywhere.ini` in your game folder. Open it in Notepad to change the look speed, fly speed, Shift speed, field of view, camera smoothing, the scoreboard, the render scale, anti-aliasing and fps cap the free cam runs at, and whether the game's own view still gets drawn. Changes kick in at the next song.

The camera comes set up slow and floaty for a cinematic look. If that's not your thing, turn up `look_speed` or turn down `smoothing` in `UserData/FpfcAnywhere.ini`. `smoothing = 0` turns the glide off. `scoreboard = 0` turns the scoreboard off.

The game draws your desktop at your VR resolution scale, which is a lot of pixels nobody sees on a stream. `render_scale = 1` draws it at the window's own size instead and took my PC from about 380 fps to 1200, and `anti_aliasing = 4` on top of that gets 1450. `fps_cap = 60` holds it at 60 if the stream only needs 60 anyway, which keeps the GPU cool and quiet. All three only kick in while the free cam is on.

## If something's wrong

A little message pops up in the bottom left if a key can't do anything right now or the free cam has a problem. It shows on stream if you're capturing the game window. There's more detail in `Logs/FpfcAnywhere.log` in your game folder.

## Building

```
dotnet build src/FpfcAnywhere -c Release
```

It looks for the game two folders up from the repo, or set `BEAT_SABER_DIR` to your game folder.

Not affiliated with Beat Games.
