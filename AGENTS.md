# CrazyBirdMod

A mod loader for the Angry Birds games on PC, with a window (`CrazyBirdMod.exe`) and a command line (`cbm.exe`).
Star Wars II is the first game that works, the others are planned. A mod is made for one game: the cheat menu is only for Star Wars II.

If you are an AI and somebody asks you for levels, birds, enemies or a whole mod, use `cbm.exe` in this folder:

    ./cbm guide          one page: a level from start to finish, and rules for AI helpers
    ./cbm guide level    the language levels are written in
    ./cbm guide tips     how far birds fly, how large things are, what makes a level fun
    ./cbm guide mods     new birds, enemies, blocks and sceneries
    ./cbm guide scripts  Lua for powers, bosses and rules
    ./cbm guide menu     own pages, cheats and tools in the menu of the game
    ./cbm help           all commands

How to work:

1. Read `cbm guide`, `cbm guide level` and `cbm guide tips` first.
2. Write the level into a text file, run `cbm check`, then `cbm picture` and look at the picture.
3. Run `cbm test --photos <folder>`. It plays the level in the real game in the background, without a window.
4. Change it until nothing falls over by itself and it can be won, but not with the first bird. Then `cbm make <mod> <file>`.

To share a mod: `cbm compile <mod>` checks it and makes one `.cbm` file in `Compiled mods/`. Others import that file.

- `Mods/` holds the mods. The cheat menu (`Mods/cheat_menu`, or https://github.com/Archive1s/CrazyBirdMod-Cheat-Menu) is a mod too, and a good example for scripts. `Play/` is built by the program, don't change anything in it.
- Never change the original game. `cbm game` says where it is and `cbm game "<folder>"` sets it. The loader finds the game by itself when it is in the same folder, next to it or installed.
- Only use `cbm play` when the person wants to play: it opens the game.
- Leave the game's registration check alone.
- `src/` is the program itself: `src/CrazyBirdMod` is the window and the shared core, `src/cbm` the command line.
