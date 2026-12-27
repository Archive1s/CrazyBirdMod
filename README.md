# CrazyBirdMod

A mod loader for the **Angry Birds games on PC**. Add a mod, switch it on, press Play. Nothing in the original game is changed or replaced.

![The Mods page of CrazyBirdMod](pictures/mods.png)

Questions, mods and levels of other people: [our Discord](https://discord.gg/nTnWca7fXk).

> [!NOTE]
> **Made using AI.** This mod loader was made with **Claude Opus 5.6 (Max, Ultra Code)** in Claude Code: the program, its tools and this page.

## Which games work

| Game | |
|---|---|
| Angry Birds Star Wars II | Works, made for version 1.5.1 |
| Angry Birds Seasons | Works since loader 1.1.0, made for version 4.1.0 |
| The other Angry Birds games on PC | Planned, one after the other |

One loader for all of them: choose the game at the top left of the window. Each game has its own mods, settings and progress.

Birds, enemies, blocks and levels are made for one game. Mods made of scripts can work with several. The [Cheat menu](https://github.com/Archive1s/CrazyBirdMod-Cheat-Menu) works with both games from version 1.1 on.

## What it can do

- **Mods are one file.** Press *Add mod*, choose a `.cbm` file, done. Zip files work too.
- **Nothing gets replaced.** New birds, enemies, blocks, levels, sceneries and sounds join the ones the game already has. Mods run in a separate copy of the game with its own progress.
- **Make your own.** The Create page has editors for birds, enemies, blocks, scenery, pictures, sounds, texts and Lua scripts, plus a full level editor.
- **Mod compiler.** It checks your mod, tries it in the real game out of sight, and packs it into one file for other people.
- **More than 80 tools and a dozen quick actions**, such as launch power, infinite birds or clone enemies. Press F1 in the game to change them while you play.
- **Hundreds of tuning sliders** for single birds, enemies and materials.
- **A command line** for making levels and mods without the window, so scripts or an AI can build levels and test them in the real game.
- The window uses the lettering of the game. It is made on your computer from your own copy.

| | |
|---|---|
| ![The bird editor](pictures/bird.png) | ![The level editor](pictures/editor.png) |
| ![The mod compiler](pictures/compiler.png) | ![The Tools page](pictures/tools.png) |

## Install

You need 64-bit Windows 10 or 11, your own copy of a game that works (Angry Birds Star Wars II or Angry Birds Seasons), and the [.NET Desktop Runtime 8 or newer](https://dotnet.microsoft.com/download/dotnet/8.0).

1. Download the zip from [Releases](../../releases) and unpack it into the folder of the game, or into a folder next to it. If you have both games, put it next to them.
2. Start `CrazyBirdMod.exe`. It finds the games by itself. If yours is somewhere else, choose its folder in Settings. The programs aren't signed, so Windows may ask before the first start.
3. Press *Add mod*, choose a mod and press *Play*.

The loader makes a folder called `Play` for the modded game by itself. The original game isn't changed, and you can delete `Play` whenever the game is closed.

A good first mod is the [Cheat menu](https://github.com/Archive1s/CrazyBirdMod-Cheat-Menu): cheats and debug tools on the Delete key, for both games.

Mods can contain scripts that run inside the game. Only add mods from people you trust.

## Make a mod and share it

1. Press *New mod* and give it a name.
2. Add birds, enemies, blocks, levels or scripts on the Create page. *Try it* shows each one in the game.
3. Press *Compile*. You get one `.cbm` file in the folder `Compiled mods`.
4. Send that file to anybody who has CrazyBirdMod.

## Command line

`cbm.exe` makes, tests and packs levels and mods. `cbm game seasons` or `cbm game sw2` chooses the game. A level is a text file, this one is for Star Wars II:

```
name: First Contact
side: light
scenery: Tatooine
birds: Qui-Gon Jinn x2, Yoda

hut at 5
enemy at 5
tower at 7.6
tnt at 6.3
wood 4x4 at 6.3 times 2
enemy at 6.3
```

```
cbm new "My levels" --author Me           make a mod
cbm check level.txt                       find mistakes
cbm picture level.txt level.png           look at the level
cbm test level.txt --photos photos        play it in the real game, in the background
cbm make my_levels level.txt              put it into the mod
cbm compile my_levels                     one file to share
```

`cbm guide` explains the rest. AI helpers should start with [AGENTS.md](AGENTS.md).

## Build it yourself

With the [.NET SDK 8 or newer](https://dotnet.microsoft.com/download):

```
dotnet publish src/CrazyBirdMod -c Release -o out
dotnet publish src/cbm -c Release -o out
```

`src/CrazyBirdMod` is the window and the shared core, `src/cbm` the command line.

## Good to know

- There are no game files here. You need your own copy, and CrazyBirdMod never writes into its folder.
- The registration check of the game is left alone.
- The idea of adding things instead of replacing them comes from Lucas' Simpsons Hit & Run Mod Launcher.
- This is a fan project. It isn't connected to or approved by Rovio, Lucasfilm, Disney or Hasbro. All names belong to their owners.
