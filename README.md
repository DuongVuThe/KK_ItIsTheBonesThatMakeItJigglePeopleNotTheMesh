# ItIsTheBonesThatMakeItJigglePeopleNotTheMesh

A Studio (CharaStudio) plugin for Koikatsu and Koikatsu Sunshine that makes bodies soft. It moves the body's own bones, so it works with every body, outfit and accessory that hangs on them.

One window, three tabs:

- **Jiggle:** what a hit does to a body.
- **Squish:** what a body's own weight and movement do to it.
- **Rhythm:** writes a steady movement of two characters as Timeline keys.

**New here? The [illustrated guide](docs/GUIDE.md) shows every step with pictures.**

![The window](docs/media/w_jiggle_feel.png)

## What it can do

- **Hits:** follow another character, an item or a Timeline row. The plugin finds the contacts itself and sends each one through the body as a wave.
- **Slaps:** key single slaps with a side, a direction and a strength.
- **Weight:** soft parts hang down, whatever way she is turned. They trail behind a movement and swing out after it.
- **Single parts:** switch each body part on or off and set it on its own. Left and right can mirror each other.
- **Accessories:** the ones worn around the hips stay on the skin when it moves.
- **Movement:** pose two characters, choose a movement, a speed and a strength, and look at a preview. Then write it as normal Timeline keys. Several sections with different speeds run into each other.
- **Bake:** write the finished motion into KKPE's bones. The scene then plays the same for people who don't have the plugin.
- **Presets:** built-in ones, and your own in every tab.
- **Timeline:** key the amounts and the strength of the hits.

Everything is saved in the Studio scene. Open the window with **Ctrl+Shift+J** (Jiggle), **Ctrl+Shift+S** (Squish) or **Ctrl+Shift+A** (Rhythm). You can change the keys in the BepInEx config.

## What it can't do

- It moves bones, not single points of the skin. A hand doesn't press a dent into the body.
- It runs in Studio only, not in the main game or the character maker.

## Requirements

- Koikatsu or Koikatsu Sunshine, with BepInEx 5
- The modding API (KKAPI in Koikatsu, KKSAPI in Koikatsu Sunshine) and ExtensibleSaveFormat
- Timeline, for Rhythm, for slaps, for keys and for baking
- KKPE, for baking into bones

## Install

Copy the file for your game to `BepInEx/plugins`:

- Koikatsu: `KK_ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.dll`
- Koikatsu Sunshine: `KKS_ItIsTheBonesThatMakeItJigglePeopleNotTheMesh.dll`

## Licence

The code is open source under the [GNU GPL, version 3](LICENSE), with [extra permissions](LICENSE-EXTRA.md):

- You may use, copy, change, share and sell it. You don't have to credit the author.
- If you share something that contains or builds on this code, its source must be open too, under the same licence.
- Pictures, videos and scenes you make with the plugin are yours, also for commercial use.
