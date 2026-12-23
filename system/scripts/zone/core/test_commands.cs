//--- Melia Script ----------------------------------------------------------
// Test Commands
//--- Description -----------------------------------------------------------
// GM commands for testing quest fights without playing them for real. Their
// results also go to the server log, for the checks in tools/track_test.
//---------------------------------------------------------------------------

using System.Linq;
using Melia.Shared.Game.Const;
using Melia.Zone.Network;
using Melia.Zone.Scripting;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Actors.Components;
using Melia.Zone.World.Quests;
using Yggdrasil.Logging;
using Yggdrasil.Util.Commands;
using static Melia.Zone.Scripting.Shortcuts;

public class TestCommandsScript : GeneralScript
{
	private const float HitRange = 500;

	protected override void Load()
	{
		AddChatCommand("hitmonster", "<percent of max HP>", "Hits the nearest enemy, as if the character had attacked it.", 50, 50, HandleHitMonster);
		AddChatCommand("queststatus", "<quest id>", "Displays the state of a quest and the active track.", 50, 50, HandleQuestStatus);
	}

	private CommandResult HandleHitMonster(Character sender, Character target, string message, string commandName, Arguments args)
	{
		if (args.Count < 1 || !float.TryParse(args.Get(0), out var percent) || percent <= 0)
			return CommandResult.InvalidArgument;

		var mob = target.Map.GetMonsters(m => m is Mob mob && !mob.IsDead && mob.Layer == target.Layer && mob.Faction != FactionType.Our_Forces && mob.Position.InRange2D(target.Position, HitRange))
			.Cast<Mob>()
			.OrderBy(m => m.Position.Get2DDistance(target.Position))
			.FirstOrDefault();

		if (mob == null)
		{
			this.Report(sender, "hitmonster: no monster in range.");
			return CommandResult.Okay;
		}

		var hpBefore = mob.Hp;
		var immune = mob.IsLocked(LockType.GetDamaged);

		// Goes through the regular damage path, so scripts listening for
		// damage and immunities behave like they do in a real fight.
		mob.TakeDamage(mob.MaxHp * percent / 100f, target);

		if (mob.Map != null)
			Send.ZC_UPDATE_ALL_STATUS(mob, mob.HpChangeCounter);

		this.Report(sender, $"hitmonster: {mob.Name} {hpBefore} -> {mob.Hp} / {mob.MaxHp} ({mob.Hp * 100 / mob.MaxHp}%){(immune ? " immune" : "")}{(mob.IsDead ? " dead" : "")}");

		return CommandResult.Okay;
	}

	private CommandResult HandleQuestStatus(Character sender, Character target, string message, string commandName, Arguments args)
	{
		if (args.Count < 1 || !long.TryParse(args.Get(0), out var id))
			return CommandResult.InvalidArgument;

		var status = "none";
		if (target.Quests.HasCompleted(new QuestId(id)))
			status = "Completed";
		else if (target.Quests.TryGetById(new QuestId(id), out var quest))
			status = quest.Status.ToString();

		this.Report(sender, $"queststatus: {id} {status}, track {target.Tracks.ActiveTrack?.Id ?? "none"}, layer {target.Layer}");

		return CommandResult.Okay;
	}

	private void Report(Character sender, string text)
	{
		sender.ServerMessage(text);
		Log.Info(text);
	}
}
