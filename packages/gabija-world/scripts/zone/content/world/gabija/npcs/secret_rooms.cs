//--- Melia Script ----------------------------------------------------------
// Secret Rooms
//--- Description -----------------------------------------------------------
// The patterned pillars that react to the Seal of Space, the hidden rooms
// behind them, and the ways back out.
//---------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Melia.Shared.Game.Const;
using Melia.Shared.World;
using Melia.Zone;
using Melia.Zone.Network;
using Melia.Zone.Scripting;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Effects;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Items;
using Melia.Zone.World.Quests;
using Yggdrasil.Logging;
using static Melia.Zone.Scripting.Shortcuts;

public class SecretRoomsScript : GeneralScript
{
	private readonly static QuestId HiddenSanctumsRevelation = new QuestId(8537);

	private const int PillarMonsterId = 152003; // secret_warp_npc
	private const float PillarRange = 40;
	private const int FadeMilliseconds = 1000;

	private readonly static Dictionary<string, Position> Rooms = new()
	{
		["d_chapel_57_7"] = new Position(950, 36, -1243),
		["f_siauliai_west"] = new Position(2826, 423, 564),
		["f_pilgrimroad_52"] = new Position(2667, 156, 147),
		["d_velniasprison_51_1"] = new Position(23, 259, -998),
		["d_velniasprison_51_4"] = new Position(380, -150, 820),
		["d_velniasprison_51_5"] = new Position(2042, -162, 30),
		["id_catacomb_25_4"] = new Position(-867, -46, -1181),
		["f_maple_25_1"] = new Position(-1988, 53, -297),
	};

	private static readonly ConcurrentDictionary<long, byte> Moving = new();

	protected override void Load()
	{
		// Pillars
		//-------------------------------------------------------------------------
		AddPillar("d_chapel_57_7", 207.53, 164.86, -582.62, -4);
		AddPillar("f_siauliai_west", 1409.85, 210.21, -245.35, -2);
		AddPillar("f_pilgrimroad_52", 1778.84, 232.13, 2016.58, -10);
		AddPillar("d_velniasprison_51_1", 0.25, 222.38, -519.13, 90);
		AddPillar("d_velniasprison_51_4", 586.75, 327.75, -165.67, 90);
		AddPillar("d_velniasprison_51_5", 1598.34, -132.55, 76.30, 90);
		AddPillar("id_catacomb_25_4", -1807.22, -58.79, -421.97, 97);
		AddPillar("f_maple_25_1", 2231.82, 158.59, 1641.54, 36);

		// Way out of the Tenet Church sanctuary
		//-------------------------------------------------------------------------
		if (IsHosted("d_chapel_57_7"))
		{
			var sanctuaryExit = AddQuestTrigger("CHAPLE577_SECRET_ROOM_WARP", "d_chapel_57_7", 944, -1135, 40, async args =>
			{
				if (args.Initiator is Character character)
					await MoveAsync(character, new Position(11, 36, -178));
			});
			sanctuaryExit?.WithEffect("F_ground020", 1, EffectLocation.Bottom);
		}

		// Way out of the Timerys Temple room
		//-------------------------------------------------------------------------
		if (IsHosted("id_catacomb_25_4"))
		{
			AddNpc(147500, L("Warp Portal"), "CATACOMB_25_4_SQ_120_OUT", "id_catacomb_25_4", -870.63, -46, -1182.42, 90, async dialog =>
			{
				await MoveAsync(dialog.Player, new Position(-1762, -58, -425));
			});
		}
	}

	/// <summary>
	/// Adds a pillar the Seal of Space reacts to.
	/// </summary>
	/// <param name="map"></param>
	/// <param name="x"></param>
	/// <param name="y"></param>
	/// <param name="z"></param>
	/// <param name="direction"></param>
	private static void AddPillar(string map, double x, double y, double z, double direction)
	{
		if (IsHosted(map))
			AddNpc(PillarMonsterId, "", "SECRET_WARP_" + map, map, x, y, z, direction);
	}

	/// <summary>
	/// Returns true if this server hosts the map. The rooms are spread over
	/// maps that different zone servers may host.
	/// </summary>
	/// <param name="map"></param>
	/// <returns></returns>
	private static bool IsHosted(string map)
		=> ZoneServer.Instance.World.TryGetMap(map, out _);

	/// <summary>
	/// Uses the Seal of Space on a nearby pillar to enter its secret room.
	/// </summary>
	[ScriptableFunction]
	public static ItemUseResult SCR_USE_KEY_OF_LEGEND_01(Character character, Item item, string strArg, float numArg1, float numArg2)
	{
		if (character.Layer != 0 || !Rooms.TryGetValue(character.Map.ClassName, out var destination))
			return ItemUseResult.OkayNotConsumed;

		var isSanctuary = character.Map.ClassName == "d_chapel_57_7";

		if (isSanctuary && !character.Quests.IsActive(HiddenSanctumsRevelation) && !character.Quests.HasCompleted(HiddenSanctumsRevelation))
			return ItemUseResult.OkayNotConsumed;

		var pillars = character.Map.GetNpcs(npc => npc.Id == PillarMonsterId && npc.Layer == character.Layer && npc.Position.Get2DDistance(character.Position) <= PillarRange);

		if (pillars.Count == 0)
		{
			character.AddonMessage(AddonMessage.NOTICE_Dm_Exclaimation, L("Use this near a pillar with a similar pattern like the Seal of Space"), 5);
			return ItemUseResult.OkayNotConsumed;
		}

		_ = MoveAsync(character, destination);

		if (isSanctuary)
			character.Quests.CompleteObjective(HiddenSanctumsRevelation, "useSeal");

		return ItemUseResult.OkayNotConsumed;
	}

	/// <summary>
	/// Fades the screen out and moves the character within the map.
	/// </summary>
	/// <param name="character"></param>
	/// <param name="destination"></param>
	/// <returns></returns>
	private static async Task MoveAsync(Character character, Position destination)
	{
		if (character.IsDead || character.Tracks.ActiveTrack != null || !Moving.TryAdd(character.ObjectId, 0))
			return;

		var map = character.Map;

		try
		{
			character.PlayAnimation("WARP");
			Send.ZC_UI_OPEN(character.Connection, "fullblack", true);

			await Task.Delay(FadeMilliseconds);

			if (character.Map == map && character.Layer == 0 && !character.IsDead)
			{
				character.Warp(map.ClassName, destination);
				Send.ZC_UI_OPEN(character.Connection, "fullblack", false);
				character.PlayAnimation("SLAND");
			}
		}
		catch (Exception ex)
		{
			Log.Error("SecretRooms: Error while moving '{0}' on '{1}': {2}", character.Name, map?.ClassName, ex);
		}
		finally
		{
			Moving.TryRemove(character.ObjectId, out _);
		}
	}
}
