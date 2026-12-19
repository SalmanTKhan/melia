//--- Melia Script ----------------------------------------------------------
// The Nepenthes at Piene Field
//---------------------------------------------------------------------------

using System;
using System.Threading.Tasks;
using Melia.Shared.Game.Const;
using Melia.Shared.World;
using Melia.Zone;
using Melia.Zone.Scripting;
using Melia.Zone.Scripting.Dialogues;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Characters.Components;
using Melia.Zone.World.Actors.Components;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Tracks;
using static Melia.Zone.Scripting.Shortcuts;

[TrackScript("GELE574_MQ_04_TRACK")]
public class Gele574Mq04Track : TrackScript
{
	private const string SapDialog = "GELE574_MQ_04_BOSS_DIALOG";
	private const string Awake = "Nepenthes.Awake";
	private const string Stunned = "Nepenthes.Stunned";
	private const string Collecting = "Nepenthes.Collecting";
	private const string SapCount = "Nepenthes.SapCount";
	private static readonly int[] HpThresholds = { 80, 50, 25 };

	protected override void Load()
	{
		SetId("GELE574_MQ_04_TRACK");
		ZoneServer.Instance.DialogFunctions.Add(SapDialog, CollectSap);
	}

	public override IActor[] OnStart(Character character, Track track)
	{
		base.OnStart(character, track);
		character.Movement.MoveTo(new Position(2295.41f, 102.65f, -771.70f));

		var boss = AddTrackActor(character, 57015, 2314.19, 102.65, -722.37, 0, new TrackActorSpec { Ai = "BasicBoss", DialogName = SapDialog });
		boss.Lock(LockType.GetDamaged);
		boss.Damaged += CheckSapThreshold;

		return new IActor[] { boss, character };
	}

	public override void OnHandOver(Character character, Track track)
	{
		HoldTrackOpen(track);

		var boss = (Mob)track.Actors[0];
		if ((track.Group != null && track.Owner != character) || boss.Vars.GetBool(Awake))
			return;

		boss.Vars.Set(Awake, true);
		boss.Unlock(LockType.GetDamaged);
		SetTrackTendency(character, track);
		CreateBattleBoxInLayer(character, track);
		character.ServerMessage(L("Weaken Nepenthes, then collect its sap while it is stunned."));
	}

	public override void OnComplete(Character character, Track track)
	{
		if (track.Actors[0] is not Mob boss || boss.Vars.GetInt(SapCount) != HpThresholds.Length)
		{
			base.OnCancel(character, track);
			return;
		}

		character.Inventory.Add(650707, HpThresholds.Length, InventoryAddType.PickUp);
		base.OnComplete(character, track);
	}

	private static void CheckSapThreshold(Mob boss, ICombatEntity attacker, float damage)
	{
		var count = boss.Vars.GetInt(SapCount);
		if (count >= HpThresholds.Length || boss.Vars.GetBool(Stunned))
			return;

		var thresholdHp = Math.Max(1, boss.MaxHp * HpThresholds[count] / 100);
		if (boss.Hp > thresholdHp)
			return;

		// Keep large hits from skipping a collection window or killing Nepenthes.
		boss.ModifyHpSafe(thresholdHp - boss.Hp, out _, out _);
		boss.Vars.Set(Stunned, true);
		boss.Lock(LockType.GetDamaged);
		boss.AddState(StateType.Stunned);
		foreach (var member in boss.Map.GetCharacters(c => c.Layer == boss.Layer))
			member.ServerMessage(L("Nepenthes is stunned. Collect its sap now!"));
	}

	private static async Task CollectSap(Dialog dialog)
	{
		var character = dialog.Player;
		var track = character.Tracks.ActiveTrack;
		if (dialog.Trigger is not Mob boss || track?.Id != "GELE574_MQ_04_TRACK" || track.Actors[0] != boss)
			return;

		lock (boss)
		{
			if (!boss.Vars.GetBool(Stunned) || boss.Vars.GetBool(Collecting))
				return;

			boss.Vars.Set(Collecting, true);
		}

		try
		{
			var result = await character.TimeActions.StartAsync(L("Collecting sap..."), L("Cancel"), "MAKING", TimeSpan.FromSeconds(2));
			if (result != TimeActionResult.Completed || character.Tracks.ActiveTrack != track || boss.Map == null)
				return;

			var count = boss.Vars.GetInt(SapCount) + 1;
			boss.Vars.Set(SapCount, count);
			boss.Vars.Set(Stunned, false);
			boss.RemoveState(StateType.Stunned);

			var members = track.Group?.Members ?? new[] { character };
			foreach (var member in members)
				member.ServerMessage(LF("Collected Spiritually Enchanted Sap! ({0}/{1})", count, HpThresholds.Length));

			if (count < HpThresholds.Length)
			{
				boss.Unlock(LockType.GetDamaged);
				boss.PlayAnimation("SKL3_TRACK");
				return;
			}

			boss.Kill(character);
			foreach (var member in members)
				member.Tracks.End(track.Id);
		}
		finally
		{
			boss.Vars.Set(Collecting, false);
		}
	}
}
