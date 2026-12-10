# Weapon Damage Tooltip

A [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) mod for **Warhammer 40,000: Rogue Trader** that adds combined damage numbers to weapon tooltips and makes tooltips more compact.

## Features

**Damage numbers**
- Each weapon ability row (e.g. Single Shot, Burst Fire, Deadeye Shot) shows its icon, its pattern (a single cell for single-target attacks), the ability name in small print, its AP cost and its **average damage** for the selected character, with that ability's own bonuses.
- Bursts are weighted by how many shots fly straight at the target, using the game's own scatter rule (Ballistic Skill, recoil, bonuses), e.g. `6.2 avg dmg ~2.3/4 hits`. Area attacks (e.g. flamers) show the damage per target.
- Hover the damage for a breakdown: hit chances of the first and later shots, the "every shot hits" maximum, and every damage modifier (base damage, flat and percent bonuses, multipliers, penetration).
- With the option turned off, the damage is shown in separate **Avg. hit** and **Avg. burst** rows below the weapon's damage row instead.

**Compact tooltips**
- The whole tooltip window is scaled down (default 85%).
- Smaller icons in ability rows (e.g. Single Shot, Burst Fire), feature rows (e.g. prerequisites) and damage-over-time rows (e.g. Burning).
- Ability name and AP cost on one line.
- Rate of fire, Range and Max ammo combined into one row.
- "(maximum 20)" shortened to "(max 20)" in the range row.

## Settings

Open the Unity Mod Manager window in game (Ctrl+F10) → *Weapon Damage Tooltip*:

| Setting | Default |
|---|---|
| Tooltip size | 85% (60–100%) |
| Ability/feature icons | 70% (40–100%) |
| Ability name and cost on one line | on |
| Rate of fire, range and ammo in one row | on |
| Average damage in the ability rows | on |

Changes apply the next time a tooltip opens.

## Installation

1. Install Unity Mod Manager (0.25.0 or newer) for Rogue Trader.
2. Copy `WeaponDamageTooltip.dll` and `Info.json` to
   `%LOCALAPPDATA%Low\Owlcat Games\Warhammer 40000 Rogue Trader\UnityModManager\WeaponDamageTooltip\`.

## Building

Requires the .NET SDK and an installed copy of the game with Unity Mod Manager.

```powershell
dotnet build -c Release
```

The build references the game's assemblies and copies the mod into the UMM mods folder. Paths can be overridden:

```powershell
dotnet build -c Release -p:RTInstallDir="D:\Games\Warhammer 40,000 Rogue Trader" -p:RTModsDir="D:\UMM\Mods"
```

Add `-p:InstallMod=false` to build without copying.

### Release zip

A Release build also writes `release\WeaponDamageTooltip-<version>.zip`: a `WeaponDamageTooltip` folder with the dll and `Info.json`, ready for Unity Mod Manager and for uploading to a GitHub release.

The zip name uses the version from `Info.json`. The build fails if it differs from `<Version>` in the project file, so bump both together. Tag the GitHub release with the same version (e.g. `v1.2.3`); ModFinder compares the tag with the installed `Info.json` and would otherwise always show an update.

Add `-p:PackRelease=false` to skip the zip.

### Publishing a release

`release.ps1` builds the release zip, tags `v<version>` on `main` and creates the GitHub release with the zip attached. Requirements: the [GitHub CLI](https://cli.github.com/), logged in once with `gh auth login`.

1. Bump the version in `Info.json` and in `<Version>` in the project file, commit and push to `main`.
2. Check first without publishing anything:

   ```powershell
   .\release.ps1 -DryRun
   ```

3. Publish, with release notes (ModFinder shows them as the changelog):

   ```powershell
   .\release.ps1 -Notes "What changed in this version"
   ```

   Without `-Notes` (or `-NotesFile`), the notes list the commit subjects since the previous release.

The script refuses to run with uncommitted changes, from a branch other than `main`, when `main` is not pushed, or when the version was already released.

## Notes

- Target- and situation-dependent bonuses (e.g. against a specific enemy) are not part of the numbers.
- The "max" abbreviation only applies to the English game text.
- If anything fails, the mod logs the error and leaves the game's tooltip unchanged.

## License

[MIT](LICENSE). This covers the mod's own code only; Warhammer 40,000: Rogue Trader and its assemblies belong to their respective owners and are not included.
