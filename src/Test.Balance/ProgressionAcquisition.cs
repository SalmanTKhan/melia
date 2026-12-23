using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Zone;
using Melia.Zone.World.Actors.Monsters;

namespace Melia.Test.Balance;

internal sealed record AcquisitionRoute(string Kind, string Source, string Map, int? Silver, float? ChancePercent,
	bool Reliable, string Detail, string Gate = null);

internal sealed class ProgressionAcquisition
{
	private const float ReliableDropPercent = 2;
	private readonly ZoneServer _server;
	private readonly Dictionary<int, List<AcquisitionRoute>> _direct = new();
	private readonly ILookup<string, RecipeData> _recipes;

	public ProgressionAcquisition(ZoneServer server, CensusMob[] mobs)
	{
		_server = server;
		_recipes = server.Data.RecipeDb.Entries.Values.ToLookup(r => r.ProductClassName, StringComparer.OrdinalIgnoreCase);
		foreach (var mob in mobs)
		foreach (var drop in mob.Data.Drops)
		{
			var chance = Mob.GetAdjustedDropRate(drop);
			if (chance <= 0)
				continue;

			foreach (var map in mob.Maps)
			{
				var gate = DropGate(server, mob, map);
				var reliable = gate == null && mob.Data.Rank == MonsterRank.Normal && chance >= ReliableDropPercent;
				Add(drop.ItemId, new("Monster drop", mob.Data.ClassName, map, null, Math.Min(chance, 100),
					reliable, $"Quantity {drop.MinAmount}–{drop.MaxAmount}; before character loot modifiers", gate));
			}
		}

		// These vendors are registered by the three city scripts. A shop row
		// without a matching NPC dialogue is not sufficient evidence.
		foreach (var city in new[] { "c_klaipe", "c_orsha", "c_fedimian" })
		{
			if (!server.World.TryGetMap(city, out _))
				continue;
			foreach (var package in server.Packages.Packages)
			{
				var path = Path.Combine(package.ScriptsDirectory, "zone/content/world/gabija/npcs/cities", city + ".cs");
				if (!File.Exists(path))
					continue;
				foreach (Match match in Regex.Matches(File.ReadAllText(path), """\bOpenShop\("([a-zA-Z0-9_]+)"\)"""))
				{
					if (!server.Data.ShopDb.TryFind(match.Groups[1].Value, out var shop))
						continue;
					foreach (var product in shop.Products.Values)
					{
						if (!server.Data.ItemDb.TryFind(product.ItemId, out var item))
							continue;
						var price = (int)((shop.IsCustom ? product.Price : item.Price) * product.PriceMultiplier);
						var reliable = product.RequiredAmount == 0 && string.IsNullOrEmpty(product.RequiredFactionId);
						var gate = reliable ? null : $"Currency quantity {product.RequiredAmount}, faction {product.RequiredFactionId}, tier {product.RequiredTierValue}";
						Add(item.Id, new("City shop", shop.Name, city, price, null, reliable, Path.GetRelativePath(".", path), gate));
					}
				}
			}
		}
		foreach (var drop in server.Data.GlobalDropDb.Entries.Values)
		{
			if (drop.ProbabilityFactor > 0)
				Add(drop.Item.Id, new("Global drop pool", drop.Item.ClassName, null, null, null, false,
					$"Weighted pool entry ({drop.ProbabilityFactor}); effective chance depends on the kill and pool"));
		}
		foreach (var map in mobs.SelectMany(m => m.Maps).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (!server.Data.MapBonusDropsDb.TryFind(map, out var bonus))
				continue;
			foreach (var drop in bonus.Items.Where(i => i.Chance > 0))
				Add(drop.ItemId, new("Map bonus drop", map, map, null, drop.Chance, false,
					$"Quantity {drop.MinAmount}–{drop.MaxAmount}; configured chance before kill conditions"));
		}
		foreach (var drop in server.Data.TreasureDropDb.Entries.Values.Where(d => d.ProbabilityFactor > 0))
			Add(drop.Item.Id, new("Treasure pool", drop.Item.ClassName, null, null, null, false,
				$"Pool weight {drop.ProbabilityFactor}; chest access unresolved"));
		foreach (var dungeon in server.Data.InstanceDungeonDb.Entries.Values)
		foreach (var item in dungeon.RewardsItems)
			Add(item.Id, new("Dungeon reward", dungeon.ClassName, dungeon.Map?.ClassName, null, null, false,
				"Completion and availability depend on the instance", $"Entry level {dungeon.Level}"));
	}

	private static string DropGate(ZoneServer server, CensusMob encounter, string map)
	{
		if (!server.Data.MapDb.TryFind(map, out var data))
			return "Map metadata missing";
		if (server.Data.InstanceDungeonDb.TryGetByMapClassName(map, out var dungeon))
			return $"Instance entry level {dungeon.Level}";
		if (data.Level > server.Conf.World.MaxLevel || encounter.Data.Level > server.Conf.World.MaxLevel)
			return "Recommended map or monster level above current cap";
		if (data.Type != MapType.Field || !AvailableMaps.Contains(map))
			return "Ordinary hunting access unverified";
		return null;
	}

	private void Add(int id, AcquisitionRoute route)
	{
		if (!_direct.TryGetValue(id, out var routes))
			_direct[id] = routes = new();
		routes.Add(route);
	}

	public AcquisitionRoute[] Routes(ItemData item, int level)
		=> Routes(item, level, new HashSet<int>()).ToArray();

	private IEnumerable<AcquisitionRoute> Routes(ItemData item, int level, HashSet<int> path)
	{
		if (!path.Add(item.Id))
			yield break;

		if (_direct.TryGetValue(item.Id, out var routes))
		foreach (var route in routes)
		{
			var withinLevel = route.Kind != "Monster drop" ||
				(_server.Data.MonsterDb.TryFind(route.Source, out var monster) && monster.Level <= level &&
				_server.Data.MapDb.TryFind(route.Map, out var map) && map.Level <= level);
			yield return route with
			{
				Reliable = route.Reliable && withinLevel,
				Gate = route.Gate ?? (withinLevel ? null : $"Recommended hunting level above {level}"),
			};
		}

		foreach (var recipe in _recipes[item.ClassName])
		{
			var requirements = recipe.Ingredients.GroupBy(i => i.ClassName, StringComparer.OrdinalIgnoreCase)
				.Select(group => (ClassName: group.Key, Amount: group.Sum(i => i.Amount))).ToList();
			if (!requirements.Any(i => string.Equals(i.ClassName, recipe.ClassName, StringComparison.OrdinalIgnoreCase)))
				requirements.Add((recipe.ClassName, 1));
			var missing = new List<string>();
			foreach (var input in requirements)
			{
				if (!_server.Data.ItemDb.TryFind(input.ClassName, out var material) ||
					!Routes(material, level, new HashSet<int>(path)).Any(r => r.Reliable))
					missing.Add(input.ClassName);
			}
			var detail = string.Join(", ", requirements.Select(i => $"{i.Amount} × {i.ClassName}"));
			if (missing.Count > 0)
				detail += $"; reliable source unresolved: {string.Join(", ", missing)}";
			yield return new("Craft", recipe.ClassName, null, null, null, missing.Count == 0, detail);
		}
	}
}


