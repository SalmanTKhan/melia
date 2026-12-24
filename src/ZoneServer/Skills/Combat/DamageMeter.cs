using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Melia.Shared.Game.Const;
using Melia.Shared.Util;
using Melia.Zone.World.Actors;

namespace Melia.Zone.Skills.Combat
{
	/// <summary>
	/// Totals the damage dealt per skill by entities that are being measured.
	/// </summary>
	public static class DamageMeter
	{
		private static readonly ConcurrentDictionary<ICombatEntity, Session> Sessions = new();

		/// <summary>
		/// Starts measuring the entity's damage, discarding earlier results.
		/// </summary>
		public static void Start(ICombatEntity attacker)
			=> Sessions[attacker] = new Session();

		/// <summary>
		/// Stops measuring the entity.
		/// </summary>
		public static void Stop(ICombatEntity attacker)
			=> Sessions.TryRemove(attacker, out _);

		/// <summary>
		/// Records a hit, if the attacker is being measured.
		/// </summary>
		/// <param name="attacker"></param>
		/// <param name="skillId"></param>
		/// <param name="damage"></param>
		/// <param name="hit">The hit's object, to count it only once.</param>
		public static void Record(IActor attacker, SkillId skillId, float damage, object hit)
		{
			if (Sessions.IsEmpty || attacker is not ICombatEntity entity || damage <= 0)
				return;

			if (Sessions.TryGetValue(entity, out var session))
				session.Add(skillId, damage, hit);
		}

		/// <summary>
		/// Returns the results per skill, or null if the entity isn't being
		/// measured.
		/// </summary>
		public static List<SkillDamage> GetResults(ICombatEntity attacker)
			=> Sessions.TryGetValue(attacker, out var session) ? session.GetResults() : null;

		private class Session
		{
			private readonly Dictionary<SkillId, SkillDamage> _skills = new();
			private readonly ConditionalWeakTable<object, object> _counted = new();

			public void Add(SkillId skillId, float damage, object hit)
			{
				lock (_skills)
				{
					if (!_counted.TryAdd(hit, null))
						return;

					var now = GameClock.Now;
					if (!_skills.TryGetValue(skillId, out var entry))
						entry = new SkillDamage(skillId, 0, 0, now, now);

					_skills[skillId] = entry with { Hits = entry.Hits + 1, Total = entry.Total + damage, Last = now };
				}
			}

			public List<SkillDamage> GetResults()
			{
				lock (_skills)
					return _skills.Values.OrderByDescending(a => a.Total).ToList();
			}
		}
	}

	/// <summary>
	/// Damage dealt with one skill.
	/// </summary>
	public record SkillDamage(SkillId SkillId, int Hits, double Total, DateTime First, DateTime Last);
}
