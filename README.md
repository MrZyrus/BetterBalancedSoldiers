# Better Balanced Soldiers

A mod for Xenonauts 2 that normalizes soldier generation so total stats add up to a consistent target total (300 base), while proportionally preserving rolled strengths/weaknesses and fully respecting rank-up upgrades and bonuses.

## Installation

### From Pre-built DLL
Copy the `BetterBalancedSoldiers` folder to your Xenonauts 2 mods directory:
- **Linux:** `~/My Games/Xenonauts 2/Mods/`
- **Windows:** `Documents\My Games\Xenonauts 2\Mods\`

Enable **Better Balanced Soldiers** in the in-game Mod Manager.

The mod folder should contain:
```text
BetterBalancedSoldiers/
  manifest.json
  assembly/common/BetterBalancedSoldiers.dll
```

## Compatibility
- **Existing Saves:** Safe to add mid-campaign. Only balances newly generated recruits after the hiring pool regenerates at least once.
- **Other Mods:** Compatible with all mods unless they also patch soldier generation (only rebalances Xenonaut soldier generation).
