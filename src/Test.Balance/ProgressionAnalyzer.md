# Gabija progression analyzer

Run from the `seasonal-server` checkout with the .NET 8 runtime and the database configuration used by the headless balance harness. The harness initializes world data and scripts without accepting client connections or starting the world loop.

```powershell
dotnet run --project src/Test.Balance -- --progression logs/balance/progression
```

`progression.md` summarizes character stats, equipment availability, and selected fights. `progression.json` contains the underlying gear, acquisition routes, maps, dungeon gates, quest references, and fight results. The output records the effective package order, client version, cap, relevant feature flags, revision, local changes, and candidate user override files.

## Reading the comparisons

- Each milestone has a physical melee, ranged physical, magic damage, and support build. Each build uses its base job at circle one and assumes the maximum job level for that circle. The stat budget follows the configured grants and the active stat point formula. At the in-cap milestones, the analyzer checks every base build's stat grants and reported properties against a disposable headless character advanced through the server's level-up path.
- Levels above the cap are projections. They extend the current stat grant rules and use acquisition sources assessed within the current cap. The audit distinguishes a higher equip requirement from a gate on acquiring an item.
- Baseline gear comes from city vendors, repeatable monster drops, or recipes whose components have reliable routes. The baseline uses a 2% adjusted chance cutoff for normal field drops, with the documented available map list and recommended level as access proxies. Reputation gates, dungeon rewards, global and treasure pools, and unresolved recipe inputs are visible in the audit. Market inventory and arbitrary quest or event rewards require further evidence.
- Upgraded gear models a successful first reinforcement with a reliably sourced anvil. It sockets a matching gem if a reliable source and socket are available. Route prices cover materials when known. Reinforcement service and socket fees may add cost.
- The sweep samples player and monster attacks through the live combat formula. Detailed benchmarks use more samples and include a representative opening damage skill. Heal output is per direct cast or per pad contact, according to the feature flag. Expected timings use stock stats and an attack cadence derived from skill data. Instance entry, spawner modifiers, scripted phases, movement, and full skill rotations can affect real fights. A missing time or damage value means the model could not estimate it.
- The Rokas and Remains section compares single-target skill rotations at levels 75 and 99. It uses Bash and Thrust, Oblique Shot and Multi Shot, or Earthquake and Energy Bolt as available, with basic attacks as filler. The simulation tracks cast time, cooldowns, overheat charges, and starting SP. Multi Shot assumes a stationary target receives all ten impacts. These estimates exclude crowd control, movement, regeneration, and pack behavior.
