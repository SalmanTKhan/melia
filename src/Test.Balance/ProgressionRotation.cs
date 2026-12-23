using System;
using System.Collections.Generic;
using System.Linq;
using Melia.Shared.Game.Const;
using Melia.Zone.Skills;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Monsters;

namespace Melia.Test.Balance;

internal static class ProgressionRotation
{
	private static readonly string[] Rokas = ["f_rokas_29", "f_rokas_30", "f_rokas_31"];
	private static readonly string[] Remains = ["f_remains_37", "f_remains_38"];

	public static bool Includes(int milestone, CensusMob mob)
		=> mob.Data.Rank == MonsterRank.Normal && mob.Data.Level is >= 75 and <= 99 &&
			(milestone == 75 && mob.Maps.Any(Rokas.Contains) || milestone == 99 && mob.Maps.Any(Remains.Contains));

	public static Skill LearnSecondSkill(Character actor, SkillId primary)
	{
		var id = primary switch
		{
			SkillId.Swordman_Bash => SkillId.Swordman_Thrust,
			SkillId.Archer_ObliqueShot => SkillId.Archer_Multishot,
			SkillId.Wizard_EarthQuake => SkillId.Wizard_EnergyBolt,
			_ => SkillId.None,
		};
		var level = id == SkillId.None ? 0 : Math.Min(5, Math.Min(actor.Job.Level - 1 - 5, actor.Skills.GetMaxLevel(id)));
		return level > 0 ? SyntheticActors.GiveSkill(actor, id, level) : null;
	}

	internal sealed record Result(double? KillSeconds, double? DefeatSeconds, double? DamageTaken,
		float SpSpent, Dictionary<string, int> Casts);

	private sealed class Action(Skill skill, CastCycle timing, HitSample sample)
	{
		public string Name { get; } = $"{skill.Id} Lv{skill.Level}";
		// Multi Shot's handler rolls ten separate hits 120 ms apart.
		// The generic hit counter sees only the damage call inside the loop.
		public float Damage { get; } = skill.Id == SkillId.Archer_Multishot ? sample.EffectiveMean * 10 : sample.EffectivePerCast;
		public double Duration { get; } = (timing.CastTimeMs +
			Math.Max(Math.Max(timing.ShootTimeMs, timing.DelayMs), skill.Id == SkillId.Archer_Multishot ? 1080 : 0)) / 1000.0;
		public double Cooldown { get; } = timing.CooldownMs / 1000;
		public int MaxCharges { get; } = timing.CastsPerCycle;
		public int Charges { get; set; } = timing.CastsPerCycle;
		public float Cost { get; } = timing.SpPerCast;
		public double Occupied => Math.Max(0.5, this.Duration);
		public double Ready { get; set; }
	}

	public static Result Measure(Character actor, Mob mob, Skill basic, Skill primary, Skill second,
		float? incomingHit, double? incomingInterval)
	{
		var actions = new[] { primary, second, basic }.Where(s => s != null)
			.Select(s => new Action(s, CastCycleModel.Measure(actor, s), HitSampler.Sample(actor, mob, s, 256)))
			.Where(a => a.Damage > 0).ToArray();
		var casts = new Dictionary<string, int>();
		var hp = mob.Properties.GetFloat(PropertyName.MHP);
		var elapsed = 0.0;
		var sp = (float)actor.MaxSp;
		while (hp > 0 && elapsed < 120)
		{
			foreach (var action in actions.Where(a => a.Charges == 0 && a.Ready <= elapsed))
				action.Charges = action.MaxCharges;
			var next = actions.Where(a => a.Charges > 0 && a.Cost <= sp)
				.MaxBy(a => a.Damage / a.Occupied);
			if (next == null)
			{
				var recharge = actions.Where(a => a.Cost <= sp).Select(a => a.Ready).DefaultIfEmpty(120).Min();
				elapsed = Math.Max(elapsed, recharge);
				continue;
			}

			elapsed += next.Occupied;
			hp -= next.Damage;
			sp -= next.Cost;
			casts[next.Name] = casts.GetValueOrDefault(next.Name) + 1;
			if (--next.Charges == 0)
				next.Ready = elapsed + next.Cooldown;
		}

		double? kill = hp <= 0 ? elapsed : null;
		double? defeat = incomingHit > 0 ? Math.Ceiling(actor.MaxHp / incomingHit.Value) * incomingInterval : null;
		double? taken = kill.HasValue && incomingHit.HasValue && incomingInterval.HasValue
			? Math.Floor(kill.Value / incomingInterval.Value) * incomingHit.Value : null;
		return new(kill, defeat, taken, actor.MaxSp - sp, casts);
	}
}
