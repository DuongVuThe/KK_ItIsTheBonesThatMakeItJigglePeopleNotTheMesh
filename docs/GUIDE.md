# How to use the plugin

Pictures on this page were made in Koikatsu Studio. Koikatsu Sunshine has the same window and the same buttons.

1. [Install and open the window](#1-install-and-open-the-window)
2. [The window](#2-the-window)
3. [Squish: give a body weight](#3-squish-give-a-body-weight)
4. [Jiggle: hits](#4-jiggle-hits)
5. [Jiggle: how the body takes a hit](#5-jiggle-how-the-body-takes-a-hit)
6. [Jiggle: slaps](#6-jiggle-slaps)
7. [Single body parts](#7-single-body-parts)
8. [Rhythm: write a movement](#8-rhythm-write-a-movement)
9. [Presets](#9-presets)
10. [Bake](#10-bake)
11. [Timeline keys](#11-timeline-keys)
12. [Saving](#12-saving)
13. [When something looks wrong](#13-when-something-looks-wrong)

---

## 1. Install and open the window

1. Copy the file for your game to `BepInEx/plugins`. The name of the Koikatsu one starts with `KK_`, that of the Koikatsu Sunshine one with `KKS_`.
2. Start Studio (`CharaStudio.exe`).
3. Press one of these keys. Each opens the window on its own tab. Pressed again there, it closes the window.

| Keys | Tab |
|---|---|
| **Ctrl+Shift+J** | Jiggle |
| **Ctrl+Shift+S** | Squish |
| **Ctrl+Shift+A** | Rhythm |

You can change the keys in the BepInEx settings (**WindowHotkey**).

## 2. The window

![The window with nobody in it](media/w_empty.png)

- **Move** it by its title. **Resize** it at its lower right corner. The place and the size are kept.
- **-** folds it to a small button. You can move that one too. Click it to get the window back.
- Point at anything, and the line at the bottom explains it.
- Sliders show the range that usually looks good. The box beside each one takes any number.

Characters are added by hand: select one in Studio's list and press **Add selected**. The tick before a name switches the plugin off for that character. The character you click in Jiggle is also the one shown in Squish.

## 3. Squish: give a body weight

![The page Weight](media/w_squish_weight.png)

1. Select a character and press **Add selected**.
2. Turn her, pose her or play the timeline. Soft parts now hang toward the floor and trail behind her movement.
3. Set how much with **Amount**.

| Setting | What it does |
|---|---|
| **Gravity** | The pull itself. Above 1 the whole body looks heavier and softer. |
| **Bounce** | 0 settles without a wobble. Higher swings past its rest. |
| **Movement** | How much her own movement throws the soft parts around. 0 leaves only the hang. |
| **Trail** | How far they drag behind while she moves, slow movements too. |
| **Limit m** | The furthest any part may go, in metres. |
| **Delay s** | How long they keep going the old way after a change of direction. |
| **Speed ×** | The wobble speed of every part. Below 1 is slower and heavier. |
| **Damping ×** | Below 1 lets every part swing more often before it stops. |

## 4. Jiggle: hits

Jiggle needs something that hits the body: another character, an item, or a movement in Timeline.

![The page Hits](media/w_jiggle_hits.png)

1. Select the character who gets hit and press **Add selected**. The hips of the nearest man are followed from the start.
2. To follow something else, use the buttons in the row **Follow**:
   - **Nearest man** follows his hips, however they are moved.
   - **Selected object** follows what is selected in Studio's list.
   - **Timeline row** reads the hits from the position row you selected in Timeline.
3. Play the timeline. The first lap finds the hits. From the second lap on, every lap is the same.

**Test hit** shows one hit without playing. The small dot behind a name lights up at every contact.

**More** opens the finer settings of one source:

| Setting | What it does |
|---|---|
| **Timing s** | Seconds later or earlier than the contact that was found. |
| **By speed** | How much harder fast movements hit. |
| **Skip small** | Movements shorter than this share of the ones around them don't count. |
| **Other end** | The hit is at the far end of the movement. |

## 5. Jiggle: how the body takes a hit

![The page Feel](media/w_jiggle_feel.png)

Start with one of the built-in presets, then change what you like:

| Setting | What it does |
|---|---|
| **Strength** | All hits together. |
| **Body rock** | Moves hips, thighs and shoulders through the character's IK. It is off while Rhythm moves the same body. |
| **Flesh** | How much the parts on the page **Parts** move. |
| **Wave** | How far behind each other the parts go. 0 moves them together. |
| **Rise s** | Seconds from the contact to the furthest point. |
| **Wobble** | Swings a second. |
| **Bounce** | 0 comes back without swinging past. |
| **Settle** | How soon the wobble dies. |

## 6. Jiggle: slaps

![The page Slaps](media/w_jiggle_slaps.png)

1. Choose the side and where the hand comes from. **Around** and **Upward** set any other direction.
2. Press **Test** to see it.
3. Move Timeline's playhead to the right moment and press **Add key**. The hand lands exactly at the key.

To change slaps later, select their keys in Timeline, set the sliders and press **Change key**. The sliders under **All her slaps** count for all of them.

## 7. Single body parts

![The page Parts](media/w_squish_parts.png)

Jiggle and Squish both have this page. Left and right stand side by side.

- The tick switches a part on or off.
- Drag its green bar to change its main value: how far it hangs in Squish, how far it goes with a hit in Jiggle. An orange bar stays behind the hit instead.
- Click a name to see all settings of that part above the list.
- With **Mirror left/right** on, the other side gets every change too.

## 8. Rhythm: write a movement

Rhythm moves two characters through Studio's own handles and writes the result as normal keys.

![The page Movement](media/w_rhythm.png)

1. Pose both characters at the point where they are closest. IK has to be on.
2. Select both in Studio's list and press **Add pair**. If the wrong one leads, press **Swap**.
3. Choose a movement, a **Speed** in strokes a second and a **Strength**.
4. Switch on **Preview**. It changes nothing in the scene.
5. Press **Write the keys**. **Clear** takes them out again, and keys that were there before come back.

The line under the buttons says what is in the way, for example IK that is off.

**Sections:** move Timeline's playhead and press **Split at the playhead**. Each section can have its own movement, speed and pose. **Blend s** sets how long one takes to run into the next.

![The page Sections](media/w_rhythm_sections.png)

**Fine tuning** holds the length of a stroke, how hard it arrives, how far waist and shoulders go along, and how the other character answers.

![The page Fine tuning](media/w_rhythm_fine.png)

## 9. Presets

Every tab has presets: in Jiggle on the page **Feel**, in Squish on **Presets**, in Rhythm on **Movement**.

- Click a preset to load it.
- Type a name and press **Save** to keep your own. The same name again overwrites it.
- **x** deletes one of yours. It asks once.

They are text files in `BepInEx/config`, one for each tab, and work in every scene.

## 10. Bake

![The page Bake](media/w_bake.png)

A bake plays the timeline through once and writes what the body does as keys.

- **KKPE bones** writes the finished bones. The scene then plays without this plugin.
- **Jiggle curves** or **Squish curves** are the plugin's own rows. You can still change some settings after, but the scene needs the plugin.
- **With Squish** (or **With Jiggle**) takes what the other tab does into the same bake.
- **Accuracy** is the most any frame may be off, in millimetres. Higher gives fewer keys.
- **Settle first** plays the timeline once before it records, so a loop closes without a jump.

Finish the movement first, then press **Bake**. **Clear** takes the bake off again. **Body rock**, neck and head are not part of a bake.

## 11. Timeline keys

Select the character. Timeline then lists rows that start with **Jiggle** and **Squish**, among them the amounts, the strength of the hits, the body rock and the slaps.

## 12. Saving

Everything you set is saved in the Studio scene. Without the plugin a scene still loads. What was baked into KKPE bones and what Rhythm wrote plays as before, the rest stands still.

## 13. When something looks wrong

| What you see | What to do |
|---|---|
| Nothing moves | Is the character in the list, with a tick before the name? Is **Amount** above 0? |
| No hits are found | Play one whole lap first. Check in **Hits** that something is followed. |
| The hits come at the wrong end of the movement | Open **More** and tick **Other end**. |
| The hits are a little early or late | Change **Timing s**. |
| A part moves too much | Lower its bar on the page **Parts**, or switch the part off. |
| A change does nothing | The part may be baked. Press **Clear** on the page **Bake**, or bake again. |
| Accessories don't follow in an old baked scene | Bake again. |
| Rhythm writes no keys | Read the line under the buttons. IK has to be on for both. |
