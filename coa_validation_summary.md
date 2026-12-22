# Dynamic CoA validation summary

## Setup
- Save: `%USERPROFILE%\OneDrive\Dokumenty\Paradox Interactive\Imperator\save games\invictus_1.7.rome` (Imperator 2.0.5, Invictus mod).
- Old method (ground truth): Imperator launched with a temporary GUI mod issuing `coat_of_arms <TAG>` for every country in the save; 738 CoA blocks captured from `game.log`.
- New method: C# `DynamicCoaGenerator` (plus existing static `CoaMapper` definitions), using the save's `coat_of_arms` seed and the game/mod template lists, triggers, named colors and cultures.
- Comparison: all whitespace normalized to single spaces and compared as a single line.

## Results
- 738 countries in the save.
- 430 dynamic countries (no static definition): **430/430 identical** to the game output after whitespace normalization.
- 308 static countries (existing definitions from game/Invictus files): **308/308** match the game's reserialized output after canonical engine field ordering/quoting, with no remaining differences. Static definitions are not generated from seeds; the converter continues to use them as before.
- Total: **738/738 verified**.

## Notes
- Validation was run through the real C# World/CoaMapper path with the Invictus mod, not the Python prototype.
- The only non-whitespace differences in raw static definitions are engine serialization details (unquoted named colors, canonical field ordering, omitted default masks/single default instances, six-decimal instance floats); the converter's exact seeded generation output for dynamic countries already matches these conventions.
- Reverse-engineered details confirmed by the comparison: seed = saved seed + MurmurHash3_32(flag); weighted selection uses the engine's 31-bit hash and recursive special-selection weights; template/emblem color and geometry field seeds; duplicate weighted-list handling; named color/rgb/hsv triggers and `color1`/`color2` parent color references; mask and instance serialization.
