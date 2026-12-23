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
using Melia.Zone.World.Actors.Effects;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Maps;
using Melia.Zone.World.Tracks;
using static Melia.Zone.Scripting.Shortcuts;

[TrackScript("GELE574_MQ_04_TRACK")]
public class Gele574Mq04Track : TrackScript
{
	private const string SapDialog = "GELE574_MQ_04_BOSS";
	private const string Awake = "Nepenthes.Awake";
	private const string Stunned = "Nepenthes.Stunned";
	private const string Collecting = "Nepenthes.Collecting";
	private const string SapCount = "Nepenthes.SapCount";
	private const string SapTarget = "Nepenthes.SapTarget";
	private const float CollectionRange = 120;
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
			this.OnCancel(character, track);
			return;
		}

		character.Inventory.Add(650707, HpThresholds.Length, InventoryAddType.PickUp);
		base.OnComplete(character, track);
	}

	public override void OnCancel(Character character, Track track)
	{
		var boss = track.Actors?[0] as Mob;
		var map = boss?.Map ?? character.Map;
		base.OnCancel(character, track);

		if (boss != null && map != null && (track.Group == null || track.Group.Ended))
			RemoveSapTarget(boss, map);
	}

	private static void CheckSapThreshold(Mob boss, ICombatEntity attacker, float damage)
	{
		var map = boss.Map;
		if (map == null)
			return;

		lock (boss)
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
			boss.SetFaction(FactionType.Neutral);

			// The client can select a normal NPC even when it treats the
			// cutscene's boss actor as a combat target.
			var direction = boss.Position.GetDirection(attacker.Position);
			var position = boss.Position.GetRelative(direction, 35);
			if (map.Ground.TryGetHeightAt(position, out var height))
				position.Y = height;

			var target = new Npc(147372, L("Collect Nepenthes Sap"), position, direction)
			{
				Layer = boss.Layer,
				Faction = FactionType.Neutral,
				UniqueName = "GELE574_MQ_04_SAP",
			};
			target.SetClickTrigger("DYNAMIC_DIALOG", dialog => CollectSap(dialog, boss));
			target.AddEffect(new AttachEffect("F_light055_blue", 2f, EffectLocation.Bottom));
			map.AddMonster(target, immediate: true);
			boss.Vars.Set(SapTarget, target.Handle);
		}

		foreach (var member in map.GetCharacters(c => c.Layer == boss.Layer))
			member.ServerMessage(L("Nepenthes is stunned. Interact with Collect Nepenthes Sap beside it."));
	}

	private static void RemoveSapTarget(Mob boss, Map map)
	{
		if (map.GetMonster(boss.Vars.GetInt(SapTarget)) is Npc target)
			map.RemoveMonster(target);

		boss.Vars.Set(SapTarget, 0);
	}

	private static Task CollectSap(Dialog dialog)
		=> dialog.Trigger is Mob boss ? CollectSap(dialog, boss) : Task.CompletedTask;

	private static async Task CollectSap(Dialog dialog, Mob boss)
	{
		var character = dialog.Player;
		var track = character.Tracks.ActiveTrack;
		if (track?.Id != "GELE574_MQ_04_TRACK" || track.Actors[0] != boss || !CanCollect(character, boss))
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
			if (result != TimeActionResult.Completed || character.Tracks.ActiveTrack != track || !CanCollect(character, boss))
				return;

			var count = boss.Vars.GetInt(SapCount) + 1;
			boss.Vars.Set(SapCount, count);
			boss.Vars.Set(Stunned, false);
			RemoveSapTarget(boss, boss.Map);
			boss.RemoveState(StateType.Stunned);
			boss.SetFaction(FactionType.Monster);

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

	private static bool CanCollect(Character character, Mob boss)
		=> !character.IsDead && boss.Map != null && character.Map == boss.Map && character.Layer == boss.Layer
			&& character.Position.InRange2D(boss.Position, CollectionRange);
}
