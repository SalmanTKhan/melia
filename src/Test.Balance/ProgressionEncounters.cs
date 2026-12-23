using System;
using System.Collections.Generic;
using System.Linq;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Zone;
using Melia.Zone.World.Spawning;

namespace Melia.Test.Balance;

internal static class ProgressionEncounters
{
	public static CensusMob[] Load(ZoneServer server)
	{
		var registrations = new List<(MonsterData Data, string[] Maps, int Population)>();
		foreach (var spawner in server.World.GetSpawners())
		{
			switch (spawner)
			{
				case MonsterSpawner normal when server.World.TryGetSpawnAreas(normal.SpawnPointsIdent, out var areas):
					registrations.Add((normal.MonsterData, areas.GetAll().Where(a => a.Map != null)
						.Select(a => a.Map.ClassName).Distinct().ToArray(), normal.MaxAmount));
					break;
				case EventMonsterSpawner timed when server.World.TryGetMap(timed.MapId, out var map):
					registrations.Add((timed.MonsterData, [map.ClassName], timed.MaxAmount));
					break;
			}
		}

		foreach (var dungeon in server.Data.InstanceDungeonDb.Entries.Values)
		{
			if (dungeon.Map == null)
				continue;
			foreach (var boss in dungeon.BossList)
				registrations.Add((boss, [dungeon.Map.ClassName], 0));
		}

		return registrations.Where(r => r.Maps.Length > 0 && r.Data?.Rank is MonsterRank.Normal
				or MonsterRank.Elite or MonsterRank.Boss or MonsterRank.Special or MonsterRank.Monster or MonsterRank.Instance)
			.GroupBy(r => r.Data.Id)
			.OrderBy(g => g.Key)
			.Select(g => new CensusMob
			{
				Data = g.First().Data,
				Maps = g.SelectMany(r => r.Maps).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray(),
				Population = g.Sum(r => r.Population),
			}).ToArray();
	}
}
