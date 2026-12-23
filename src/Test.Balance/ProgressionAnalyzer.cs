using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Shared.Versioning;
using Melia.Zone;
using Melia.Zone.Scripting;
using Melia.Zone.Skills;
using Melia.Zone.Skills.Combat;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Items;

namespace Melia.Test.Balance;

internal static class ProgressionAnalyzer
{
	private static readonly int[] Levels = [75, 99, 125, 150, 270];
	private static readonly (string Name, string Job, string Primary, SkillId Skill, int Gem)[] Builds =
	[
		("Physical melee", "Swordman", "STR", SkillId.Swordman_Bash, 643501),
		("Ranged physical", "Archer", "DEX", SkillId.Archer_ObliqueShot, 643504),
		("Magic damage", "Wizard", "INT", SkillId.Wizard_EarthQuake, 643502),
		("Support", "Cleric", "SPR", SkillId.Cleric_Heal, 643817),
	];

	private static readonly (EquipSlot Slot, EquipType Type)[] Armor =
	[
		(EquipSlot.Top, EquipType.Shirt), (EquipSlot.Pants, EquipType.Pants),
		(EquipSlot.Gloves, EquipType.Gloves), (EquipSlot.Shoes, EquipType.Boots),
		(EquipSlot.Necklace, EquipType.Neck), (EquipSlot.Bracelet1, EquipType.Ring),
	];

	private static readonly string[] Stats =
	[
		PropertyName.STR, PropertyName.DEX, PropertyName.CON, PropertyName.INT, PropertyName.MNA,
		PropertyName.MHP, PropertyName.MSP, PropertyName.MINPATK, PropertyName.MAXPATK,
		PropertyName.MINMATK, PropertyName.MAXMATK, PropertyName.DEF, PropertyName.MDEF,
		PropertyName.HR, PropertyName.DR, PropertyName.CRTHR, PropertyName.HEAL_PWR,
	];

	private sealed record Gear(string Slot, int Id, string Name, int RequiredLevel, int Refine, int? Gem,
		AcquisitionRoute Source, AcquisitionRoute AnvilSource, AcquisitionRoute GemSource);
	private sealed record Profile(int Level, bool Projection, string Build, string Job, string Upgrade,
		int StatPoints, StatSpread Allocation, int JobLevel, string BasicAttack, string Skill, int SkillLevel,
		Dictionary<string, float> Stats, List<Gear> Gear, float? HealPerApplication, long? TotalExp, long? NextExp);
	private sealed record Fight(int MonsterId, string Monster, int Level, string Rank, string[] Maps, bool Benchmark,
		float Hp, float PhysicalDefense, float MagicDefense, float OutgoingHit, float? SkillHit, float? IncomingHit,
		float? DamageTaken, double? SecondsToKill, double? SecondsToDefeat, string IncomingSkill,
		int Samples, int Population, int Exp, int JobExp);
	private sealed record Target(Mob Mob, Skill Reply, double? Interval);

	public static int Run(string[] args)
	{
		if (args.Length != 2)
		{
			Console.Error.WriteLine("Usage: Test.Balance --progression OUTPUT_DIRECTORY");
			return 2;
		}

		var output = Path.GetFullPath(args[1]);
		var server = new BalanceHost().Server;
		var cap = server.Conf.World.MaxLevel;
		var mobs = ProgressionEncounters.Load(server);
		var targets = mobs.ToDictionary(m => m.Data.Id, m => CreateTarget(m.Data, server));
		Console.WriteLine($"Found {mobs.Length} monster templates in registered encounters.");
		var acquisition = new ProgressionAcquisition(server, mobs);
		var items = server.Data.ItemDb.Entries.Values.OrderBy(i => i.Id).ToArray();
		var equipment = items.Where(i => i.Type == ItemType.Equip && !string.IsNullOrEmpty(i.EquipSlot)).ToArray();
		var report = new StringBuilder("# Gabija progression and balance\n\n");
		var revision = ReadGit("rev-parse HEAD") ?? "unknown";
		var dirty = ReadGit("status --porcelain");
		var overrideFiles = Directory.Exists("user") ? Directory.EnumerateFiles("user", "*", SearchOption.AllDirectories)
			.Where(p => p.Split(Path.DirectorySeparatorChar).Any(d => d is "conf" or "db" or "scripts"))
			.Order(StringComparer.Ordinal).ToArray() : [];
		var packages = server.Packages.Packages.Select(p => p.Name).ToArray();
		report.AppendLine($"Revision `{revision}`. Client `{Versions.Client}`. Level cap **{cap}**.");
		if (!string.IsNullOrEmpty(dirty))
			report.AppendLine("\nThis run includes local checkout changes. The revision alone is insufficient to reproduce it.");
		report.AppendLine($"\nEffective packages in load order: {string.Join(", ", packages)}.");
		var noStatByLevel = Feature.IsEnabled("NoStatByLevel");
		report.AppendLine($"\nAbove-cap profiles use gear sources within the current cap. Builds use their base job at circle one. NoStatByLevel is {(noStatByLevel ? "enabled" : "disabled")}. Bonus points from quests and statues are omitted.");
		report.AppendLine("\nMatchups use sampled server hits against stock monster properties. Timings use the server’s cast and cooldown data. Benchmarks include one opening skill hit if learned and affordable, then basic attacks. The broad sweep uses basic attacks only. An attack interval floors at 0.5 seconds. Movement, recovery, AI rotations, and encounter mechanics are omitted.");
		report.AppendLine("\nDrop reliability assumes a configured chance of at least 2% from a normal monster within the character and map level. Map access uses the maintained available-map list. Scripted gates can still apply.");
		report.AppendLine("\n| Level | Build | Gear | HP | SP | PATK | MATK | DEF / MDEF | Heal power | Weapon |");
		report.AppendLine("|---:|---|---|---:|---:|---:|---:|---:|---:|---|");

		var profiles = new List<object>();
		var gearSummary = new StringBuilder("\n## Equipment availability\n\n| Level | Equip records | Reliable sources | Other documented routes | Unresolved |\n|---:|---:|---:|---:|---:|\n");
		var benchmarkReport = new StringBuilder("\n## Benchmark fights\n\n| Milestone | Build | Gear | Monster | Rank | HP | Outgoing hit | Incoming hit | Kill (s) | Defeat (s) |\n|---:|---|---|---|---|---:|---:|---:|---:|---:|\n");
		var fieldReport = new StringBuilder("\n## Rokas and Remains skill rotations\n\n" +
			"Single-target estimates use two learned damage skills and basic attacks, prioritizing damage per action while tracking SP, cast time, cooldown, and overheat. " +
			"All sampled hits in a cast are assumed to connect with the same target subject to the combat formula. " +
			"Defeat time assumes continuous use of the monster’s first defined attack. Movement, crowd control, recovery, additional targets, and player input timing are omitted.\n\n" +
			"| Level | Build | Gear | Monster | Kill (s) | Defeat (s) | Damage by kill | SP spent |\n|---:|---|---|---|---:|---:|---:|---:|\n");
		var audit = new List<object>();
		var maps = server.Data.MapDb.Entries.Values.OrderBy(m => m.Id).Select(m => new
		{
			m.Id, m.ClassName, m.Name, m.Level, Type = m.Type.ToString(), ListedAvailable = AvailableMaps.Contains(m.ClassName),
			RegisteredDungeon = server.Data.InstanceDungeonDb.TryGetByMapClassName(m.ClassName, out _),
			AboveCapRecommended = m.Level > cap,
		}).ToArray();
		var dungeons = server.Data.InstanceDungeonDb.Entries.Values.OrderBy(d => d.Id).Select(d => new
		{
			d.Id, d.ClassName, d.Name, d.Level, d.MaxLevel, d.MaxPlayers, d.GearScore, d.AbilityScore,
			Map = d.Map?.ClassName, AdmissionItem = d.AdmissionItem?.ClassName, d.AdmissionItemCount,
		}).ToArray();
		var quests = server.Data.QuestDb.Entries.Values.OrderBy(q => q.Id).Select(q => new
		{
			q.Id, q.ClassName, q.Name, q.StartMap, q.ProgMap, q.EndMap, q.RequiredQuests, q.RequiredQuestItem,
		}).ToArray();
		var routesByLevel = new Dictionary<int, Dictionary<int, AcquisitionRoute[]>>();

		foreach (var level in Levels)
		{
			Console.WriteLine($"Analyzing progression milestone {level}.");
			var routeLevel = Math.Min(level, cap);
			if (!routesByLevel.TryGetValue(routeLevel, out var routes))
				routesByLevel[routeLevel] = routes = items.ToDictionary(i => i.Id, i => acquisition.Routes(i, routeLevel));
			var eligible = equipment.Where(i => i.MinLevel <= level).ToArray();
			var reliable = eligible.Count(i => routes[i.Id].Any(r => r.Reliable));
			var unresolved = eligible.Count(i => routes[i.Id].Length == 0);
			gearSummary.AppendLine($"| {level} | {eligible.Length} | {reliable} | {eligible.Length - reliable - unresolved} | {unresolved} |");
			foreach (var item in eligible)
				audit.Add(new
				{
					Level = level, item.Id, item.ClassName, item.Name, item.MinLevel, item.EquipSlot,
					EligibleJobs = Builds.Where(b => JobCatalog.TryGet(b.Job, out var j) && item.CanJobEquip(j.BaseJob)).Select(b => b.Job),
					AboveCapRequirement = item.MinLevel > cap, Routes = routes[item.Id],
				});

			var benchmarks = new[] { MonsterRank.Normal, MonsterRank.Elite, MonsterRank.Boss }
				.Select(rank => mobs.Where(m => m.Data.Rank == rank && m.Data.Hp > 0)
					.OrderBy(m => Math.Abs(m.Data.Level - level)).ThenBy(m => m.Data.Id).FirstOrDefault())
				.Where(m => m != null).Select(m => m.Data.Id).ToHashSet();

			foreach (var (name, prefix, primary, skillId, gemId) in Builds)
			{
				if (!JobCatalog.TryGet(prefix, out var job))
					throw new InvalidOperationException($"Missing job catalog entry for {prefix}.");

				foreach (var upgraded in new[] { false, true })
				{
					var levelGrant = StatPoints(level, server);
					var points = noStatByLevel ? 0 : levelGrant;
					var allocation = StatSpread.AllIn(primary, points * 4 / 5);
					allocation.Con = points - points * 4 / 5;
					var actor = SyntheticActors.CreateCharacter(job.JobId, level, allocation);
					try
					{
						actor.Properties.SetFloat(PropertyName.StatByLevel, levelGrant);
						if (actor.Properties.GetFloat(PropertyName.StatPoint) != points)
							throw new InvalidOperationException($"Level {level} allocation budget disagrees with the server's StatPoint formula.");
						actor.Properties.SetFloat(PropertyName.UsedStat, points);
						actor.Job.TotalExp = actor.Job.TotalMaxExp;
						var gear = Equip(actor, job, equipment, routes, level, upgraded, gemId);
						actor.Properties.InvalidateAll();
						var stats = Stats.ToDictionary(p => p, p => actor.Properties.GetFloat(p));
						if (!upgraded && level <= cap)
							VerifyCharacter(level, job, allocation, levelGrant, points, gear, stats);
						var weapon = gear.FirstOrDefault(g => g.Slot == nameof(EquipSlot.RightHand));
						var type = weapon == null ? EquipType.None : server.Data.ItemDb.Find(weapon.Id).EquipType1;
						var attack = SyntheticActors.GiveSkill(actor, BasicAttacks.For(job, type), 1);
						var skillLevel = Math.Min(5, actor.Skills.GetMaxLevel(skillId));
						var skill = skillLevel > 0 ? SyntheticActors.GiveSkill(actor, skillId, skillLevel) : null;
						float? heal = skill != null && skillId == SkillId.Cleric_Heal
							? ScriptableFunctions.Combat.Get("SCR_CalculateHeal")(actor, actor, skill, new SkillModifier(), new SkillHitResult())
							: null;
						var exp = server.Data.ExpDb;
						var profile = new Profile(level, level > cap, name, prefix, upgraded ? "Upgraded" : "Base",
							points, allocation, actor.Job.Level, attack.Id.ToString(), skillId.ToString(), skillLevel, stats, gear, heal,
							level <= exp.GetMaxLevel() ? exp.GetTotalExp(level) : null,
							level < cap && level <= exp.GetMaxLevel() ? exp.GetNextExp(level) : null);
						var attackSeconds = AttackSeconds(actor, attack);
						var opener = skillId == SkillId.Cleric_Heal || skill == null ? null : skill;
						var openingCycle = opener == null ? null : CastCycleModel.Measure(actor, opener);
						var fights = mobs.Select(m => Measure(actor, attack, attackSeconds, opener, openingCycle,
							m, targets[m.Data.Id], benchmarks.Contains(m.Data.Id))).ToArray();
						var fieldFights = new List<object>();
						if (opener != null && level is 75 or 99)
						{
							var second = ProgressionRotation.LearnSecondSkill(actor, skillId);
							foreach (var encounter in mobs.Where(m => ProgressionRotation.Includes(level, m)))
							{
								var target = targets[encounter.Data.Id];
								var incoming = target.Reply == null ? null : (float?)HitSampler.Sample(target.Mob, actor, target.Reply, 256).EffectiveMean;
								var result = ProgressionRotation.Measure(actor, target.Mob, attack, opener, second, incoming, target.Interval);
								fieldFights.Add(new { MonsterId = encounter.Data.Id, encounter.Data.ClassName, encounter.Maps, Result = result });
								fieldReport.AppendLine($"| {level} | {name} | {profile.Upgrade} | {encounter.Data.ClassName} | {Format(result.KillSeconds)} | {Format(result.DefeatSeconds)} | {Format(result.DamageTaken)} | {result.SpSpent:F1} |");
							}
						}
						profiles.Add(new { Character = profile, Fights = fights, FieldRotations = fieldFights });
						foreach (var fight in fights.Where(f => f.Benchmark))
							benchmarkReport.AppendLine($"| {level} | {name} | {profile.Upgrade} | {fight.Monster} ({fight.Level}) | {fight.Rank} | {fight.Hp:F0} | {fight.OutgoingHit:F1} | {Format(fight.IncomingHit)} | {Format(fight.SecondsToKill)} | {Format(fight.SecondsToDefeat)} |");
						report.AppendLine($"| {level}{(level > cap ? "*" : "")} | {name} | {profile.Upgrade} | {stats[PropertyName.MHP]:F0} | {stats[PropertyName.MSP]:F0} | {stats[PropertyName.MINPATK]:F0}–{stats[PropertyName.MAXPATK]:F0} | {stats[PropertyName.MINMATK]:F0}–{stats[PropertyName.MAXMATK]:F0} | {stats[PropertyName.DEF]:F0} / {stats[PropertyName.MDEF]:F0} | {stats[PropertyName.HEAL_PWR]:F0} | {weapon?.Name ?? "No verified weapon"} |");
					}
					finally
					{
						SyntheticActors.Cleanup(actor);
					}
				}
			}
		}

		report.AppendLine("\n* Above-cap projection.");
		report.Append(gearSummary);
		report.Append(benchmarkReport);
		report.Append(fieldReport);
		report.AppendLine($"\nScreened {mobs.Length} monsters, {profiles.Count} loadouts, and {audit.Count} equipment and level combinations. The JSON includes individual routes, stats, matchups and benchmark markers.");
		Directory.CreateDirectory(output);
		using (var json = File.Create(Path.Combine(output, "progression.json")))
			JsonSerializer.Serialize(json, new
		{
			Revision = revision, ClientVersion = Versions.Client, Packages = packages, Cap = cap, Maps = maps, Dungeons = dungeons, Quests = quests,
			WorkingTree = dirty?.Split('\n', StringSplitOptions.RemoveEmptyEntries), UserOverrideFiles = overrideFiles,
			server.Conf.World.ClassCircleSystem, DirectClericHeal = Feature.IsEnabled("DirectClericHeal"),
			StatsPerLevel = server.Conf.World.StatsPerLevel, Thresholds = server.Conf.World.ExtraStatsLevels, NoStatByLevel = noStatByLevel,
			Equipment = audit, Profiles = profiles,
		}, new JsonSerializerOptions { WriteIndented = true });
		File.WriteAllText(Path.Combine(output, "progression.md"), report.ToString());
		Console.WriteLine($"Progression report written to {output}");
		return 0;
	}

	private static string Format(double? value) => value?.ToString("F1") ?? "—";

	private static void VerifyCharacter(int level, JobEntry job, StatSpread allocation, int levelGrant,
		int spent, List<Gear> gear, Dictionary<string, float> stats)
	{
		var fixture = SyntheticActors.CreateCharacter(job.JobId, 1, allocation);
		try
		{
			fixture.LevelUp(level - 1);
			if (fixture.Level != level || (int)fixture.Properties.GetFloat(PropertyName.StatByLevel) != levelGrant)
				throw new InvalidOperationException($"Level {level} grant disagrees with the server's level-up path.");
			fixture.Job.TotalExp = fixture.Job.TotalMaxExp;
			fixture.Properties.SetFloat(PropertyName.UsedStat, spent);
			foreach (var item in gear)
				fixture.Inventory.SetEquipSilent(Enum.Parse<EquipSlot>(item.Slot), new Item(item.Id));
			fixture.Properties.InvalidateAll();
			foreach (var (name, value) in stats)
			{
				var expected = fixture.Properties.GetFloat(name);
				if (!float.IsFinite(expected) || Math.Abs(value - expected) > 0.001f)
					throw new InvalidOperationException($"{job.JobId} at level {level}: {name} is {value}, expected {expected} from the server's level-up path.");
			}
		}
		finally
		{
			SyntheticActors.Cleanup(fixture);
		}
	}

	private static int StatPoints(int level, ZoneServer server)
	{
		var conf = server.Conf.World;
		return (int)((level - 1) * conf.StatsPerLevel +
			Enumerable.Range(2, level - 1).Sum(l => conf.ExtraStatsLevels.TakeWhile(t => l >= t).Count()));
	}

	private static List<Gear> Equip(Character actor, JobEntry job, ItemData[] equipment,
		Dictionary<int, AcquisitionRoute[]> routes, int level, bool upgraded, int gemId)
	{
		var set = new List<Gear>();
		var candidates = equipment.Where(i => i.MinLevel <= level && i.CanJobEquip(job.BaseJob) &&
			routes[i.Id].Any(r => r.Reliable)).ToArray();
		var anvil = routes.GetValueOrDefault(643002)?.FirstOrDefault(r => r.Reliable);
		var gem = routes.GetValueOrDefault(gemId)?.FirstOrDefault(r => r.Reliable);
		EquipSlotItem(EquipSlot.RightHand, candidates.Where(i => job.Weapons.Contains(i.EquipType1))
			.OrderByDescending(i => job.BaseJob == JobClass.Wizard || job.BaseJob == JobClass.Cleric ? i.MAtk : i.MaxAtk)
			.ThenByDescending(i => i.MinLevel).FirstOrDefault());
		foreach (var (slot, type) in Armor)
			EquipSlotItem(slot, candidates.Where(i => i.EquipType1 == type)
				.OrderByDescending(i => i.Def + i.MDef).ThenByDescending(i => i.MinLevel).FirstOrDefault());
		return set;

		void EquipSlotItem(EquipSlot slot, ItemData data)
		{
			if (data == null)
				return;
			var item = new Item(data.Id);
			var refine = upgraded && anvil != null && item.IsRefinable ? 1 : 0;
			if (refine > 0)
				item.Properties.SetFloat(PropertyName.Reinforce_2, refine);
			int? socketed = null;
			if (upgraded && gem != null && slot == EquipSlot.RightHand && item.MaxSockets > 0)
			{
				if (!item.HasSockets)
					item.CreateSocket(0);
				item.SocketGem(new Item(gemId));
				socketed = gemId;
			}
			actor.Inventory.SetEquipSilent(slot, item);
			set.Add(new(slot.ToString(), data.Id, data.Name, data.MinLevel, refine, socketed,
				routes[data.Id].First(r => r.Reliable), refine > 0 ? anvil : null, socketed.HasValue ? gem : null));
		}
	}

	private static Target CreateTarget(MonsterData data, ZoneServer server)
	{
		var mob = new Mob(data.Id, RelationType.Enemy);
		var entry = data.Skills.FirstOrDefault(s => server.Data.SkillDb.Find(s.SkillId) != null);
		var reply = entry == null ? null : new Skill(mob, entry.SkillId);
		return new(mob, reply, reply == null ? null : AttackSeconds(mob, reply));
	}

	private static Fight Measure(Character actor, Skill attack, double attackSeconds, Skill skill, CastCycle openingCycle,
		CensusMob encounter, Target target, bool benchmark)
	{
		var data = encounter.Data;
		var mob = target.Mob;
		var hp = mob.Properties.GetFloat(PropertyName.MHP);
		var samples = benchmark ? 256 : 8;
		var outgoing = HitSampler.Sample(actor, mob, attack, samples).EffectiveMean;
		float? opener = !benchmark || openingCycle == null || openingCycle.SpPerCast > actor.MaxSp
			? null : HitSampler.Sample(actor, mob, skill, samples).EffectiveMean;
		float? incoming = target.Reply == null ? null : HitSampler.Sample(mob, actor, target.Reply, samples).EffectiveMean;
		var remaining = Math.Max(0, hp - (opener ?? 0));
		var openingSeconds = opener.HasValue ? (openingCycle.CastTimeMs + Math.Max(openingCycle.ShootTimeMs, openingCycle.DelayMs)) / 1000 : 0;
		double? ttk = remaining <= 0 ? openingSeconds : outgoing > 0 ? Math.Ceiling(remaining / outgoing) * attackSeconds + openingSeconds : null;
		float? damage = ttk.HasValue && incoming.HasValue ? (float)Math.Floor(ttk.Value / target.Interval.Value) * incoming.Value : null;
		double? death = incoming > 0 ? Math.Ceiling(actor.MaxHp / incoming.Value) * target.Interval : null;
		return new(data.Id, data.ClassName, data.Level, data.Rank.ToString(), encounter.Maps, benchmark, hp,
			mob.Properties.GetFloat(PropertyName.DEF), mob.Properties.GetFloat(PropertyName.MDEF),
			outgoing, opener, incoming, damage, ttk, death, target.Reply?.Id.ToString(), samples,
			encounter.Population, data.Exp, data.JobExp);
	}

	private static double AttackSeconds(Melia.Zone.World.Actors.ICombatEntity actor, Skill attack)
	{
		var cycle = CastCycleModel.Measure(actor, attack);
		return Math.Max(0.5, cycle.CycleMs / (1000.0 * cycle.CastsPerCycle));
	}

	private static string ReadGit(string command)
	{
		var info = new ProcessStartInfo("git", command) { RedirectStandardOutput = true, UseShellExecute = false };
		using var git = Process.Start(info);
		var output = git.StandardOutput.ReadToEnd().TrimEnd();
		git.WaitForExit();
		return git.ExitCode == 0 ? output : null;
	}
}

