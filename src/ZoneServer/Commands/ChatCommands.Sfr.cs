using System;
using System.Collections.Concurrent;
using System.Globalization;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Zone.Skills.Combat;
using Melia.Zone.World.Actors.Characters;
using Yggdrasil.Util.Commands;

namespace Melia.Zone.Commands
{
	public partial class ChatCommands
	{
		/// <summary>
		/// Factors skills had before they were first changed via >sfr.
		/// </summary>
		private readonly ConcurrentDictionary<SkillId, (float Factor, float FactorByLevel)> _originalFactors = new();

		/// <summary>
		/// Shows or changes a skill's factor values in memory.
		/// </summary>
		private CommandResult HandleSfr(Character sender, Character target, string message, string command, Arguments args)
		{
			if (args.Count < 1)
				return CommandResult.InvalidArgument;

			if (args.Count == 1 && args.Get(0) == "reload")
			{
				try
				{
					ZoneServer.Instance.ReloadSkillOverrides();
				}
				catch (Exception ex)
				{
					sender.ServerMessage("Reload failed: {0}", ex.Message);
					return CommandResult.Okay;
				}

				_originalFactors.Clear();
				RefreshSkills(null);
				sender.ServerMessage("Skill overrides reloaded.");
				return CommandResult.Okay;
			}

			if (!ZoneServer.Instance.Data.SkillDb.TryFind(args.Get(0), out var data))
			{
				sender.ServerMessage("Skill '{0}' not found.", args.Get(0));
				return CommandResult.Okay;
			}

			if (args.Count == 2 && args.Get(1) == "reset")
			{
				if (_originalFactors.TryRemove(data.Id, out var original))
					SetFactors(data, original.Factor, original.FactorByLevel);
			}
			else if (args.Count == 3)
			{
				if (!float.TryParse(args.Get(1), NumberStyles.Float, CultureInfo.InvariantCulture, out var factor) ||
					!float.TryParse(args.Get(2), NumberStyles.Float, CultureInfo.InvariantCulture, out var factorByLevel))
					return CommandResult.InvalidArgument;

				_originalFactors.TryAdd(data.Id, (data.Factor, data.FactorByLevel));
				sender.ServerMessage("Before: factor {0}, per level {1}", data.Factor, data.FactorByLevel);
				SetFactors(data, factor, factorByLevel);
			}
			else if (args.Count != 1)
			{
				return CommandResult.InvalidArgument;
			}

			sender.ServerMessage("{0}: factor {1}, per level {2}", data.ClassName, data.Factor, data.FactorByLevel);
			sender.ServerMessage("Base SFR at Lv1 {0:0.#}, Lv5 {1:0.#}, Lv10 {2:0.#}, Lv15 {3:0.#}",
				data.Factor + data.FactorByLevel, data.Factor + data.FactorByLevel * 5,
				data.Factor + data.FactorByLevel * 10, data.Factor + data.FactorByLevel * 15);

			if (target.Skills.TryGet(data.Id, out var skill))
				sender.ServerMessage("SFR at Lv{0}, with bonuses: {1:0.#}", skill.Level, skill.SkillFactor);

			return CommandResult.Okay;
		}

		/// <summary>
		/// Changes the skill's factors and updates the characters using it.
		/// </summary>
		private static void SetFactors(SkillData data, float factor, float factorByLevel)
		{
			data.Factor = factor;
			data.FactorByLevel = factorByLevel;
			RefreshSkills(data);
		}

		/// <summary>
		/// Recalculates the skill properties of all online characters.
		/// </summary>
		/// <param name="changed">Data that was changed, or null if any could have.</param>
		private static void RefreshSkills(SkillData changed)
		{
			foreach (var character in ZoneServer.Instance.World.GetCharacters())
			{
				// Skills learned before a >reloaddata hold their own data object.
				if (changed != null && character.Skills.TryGet(changed.Id, out var skill))
				{
					skill.Data.Factor = changed.Factor;
					skill.Data.FactorByLevel = changed.FactorByLevel;
				}

				character.Skills.InvalidateAll();
			}
		}

		/// <summary>
		/// Starts, shows or stops the damage measurement.
		/// </summary>
		private CommandResult HandleDamageMeter(Character sender, Character target, string message, string command, Arguments args)
		{
			var action = args.Count > 0 ? args.Get(0) : "show";

			if (action == "start")
			{
				DamageMeter.Start(target);
				sender.ServerMessage("Damage meter started.");
				return CommandResult.Okay;
			}

			if (action != "show" && action != "stop")
				return CommandResult.InvalidArgument;

			var results = DamageMeter.GetResults(target);
			if (results == null)
			{
				sender.ServerMessage("Damage meter isn't running, use 'start' first.");
				return CommandResult.Okay;
			}

			if (results.Count == 0)
				sender.ServerMessage("No damage recorded.");

			foreach (var result in results)
			{
				var seconds = (result.Last - result.First).TotalSeconds;
				var dps = seconds > 0 ? (result.Total / seconds).ToString("N0") : "-";

				sender.ServerMessage("{0}: {1} hits, total {2:N0}, avg {3:N0}, DPS {4}",
					result.SkillId, result.Hits, result.Total, result.Total / result.Hits, dps);
			}

			if (action == "stop")
				DamageMeter.Stop(target);

			return CommandResult.Okay;
		}
	}
}
