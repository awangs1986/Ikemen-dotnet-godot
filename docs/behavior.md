# Compare behavior at a logic tick

A host refresh and a combat tick can differ during slow motion, pauses or replay. Start with the same content, starting state, input sequence and seed. Keep the upstream and port build identities separate.

1. **Isolate an action.** Start at a fixed distance and press one button once. Check input recognition, the active state and the first attack box.
2. **Check both sides of a boundary.** Repeat at a distance just outside the attack. Record contact, hit pause, damage and the first actionable tick for both fighters.
3. **Check a full match.** Compare the round timer, event order, winner and persisted results. Replay the recorded inputs. A matching final score alone can hide earlier differences.
4. **Find the first difference.** Preserve the preceding input and frame. Distinguish a missing observer field from a change in game behavior. Compare UI ticks and combat ticks separately.

## Relevant tools

- [MatchTrace](../tools/MatchTrace/) drives the .NET simulation and produces structured output.
- [Reference fixtures](../tools/ikemen-reference/) exercise the upstream engine. The reference tooling may require the pinned upstream source and game data.
- [The comparison tool](../tools/parity_acceptance.py) reads explicit comparison descriptions and evidence. Some historical scenarios need external inputs. This repository does not contain a full release acceptance archive.
- [Core checks](../tests/Ikemen.Core.Tests/) are console programs. Run a focused check on your development machine with `dotnet run --project tests/Ikemen.Core.Tests`.

Do not infer input timing or collision boundaries from encoded video. Verify the display, audio output, physical controls and network conditions separately when those are part of the claim. Only publish reproducers that you have permission to share.
