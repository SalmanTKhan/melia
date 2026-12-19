using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Shared.Util;
using Melia.Shared.Versioning;
using Melia.Shared.World;
using Melia.Zone.Network;
using Melia.Zone.Skills;
using Melia.Zone.Skills.SplashAreas;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Maps;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Yggdrasil.Geometry;
using Path = System.IO.Path;

namespace Melia.Zone
{
	public static class Debug
	{
		private static int _rangePreviewCounter = 0;

		/// <summary>
		/// Returns whether mob skill announcements are sent.
		/// </summary>
		public static bool MobSkillAnnounceEnabled { get; set; }

		/// <summary>
		/// Temporarily visualizes the shape on the map using friendly
		/// monsters and range previews.
		/// </summary>
		/// <param name="map"></param>
		/// <param name="shape"></param>
		/// <param name="duration"></param>
		/// <param name="edgePoints"></param>
		/// <param name="rangePreview"></param>
		public static void ShowShape(Map map, IShapeF shape, TimeSpan? duration = null, bool edgePoints = false, bool rangePreview = true)
		{
			if (Versions.Client == KnownVersions.ClosedBeta1)
			{
				edgePoints = true;
				rangePreview = false;
			}
			if (duration == null)
				duration = TimeSpan.FromSeconds(5);

			if (edgePoints)
			{
				var monsterId = 41094;
				if (Versions.Client == KnownVersions.ClosedBeta1)
					monsterId = 10005;
				foreach (var point in shape.GetEdgePoints())
				{
					var pos = new Position(point.X, 0, point.Y);
					var height = map.Ground.GetHeightAt(pos);
					pos.Y = height;

					var monster = new Mob(monsterId);
					monster.Faction = FactionType.Neutral;
					monster.Position = pos;
					monster.DisappearTime = DateTime.Now.Add((TimeSpan)duration);
					map.AddMonster(monster);
				}
			}

			if (rangePreview)
			{
				var uniqueName = "DebugPreview_" + System.Threading.Interlocked.Increment(ref _rangePreviewCounter);

				if (shape is ISplashArea splashArea)
				{
					Send.ZC_START_RANGE_PREVIEW(map, 0, uniqueName, (TimeSpan)duration, splashArea);
				}
				else
				{
					var center = shape.Center;
					var centerPos = new Position(center.X, 0, center.Y);
					centerPos.Y = map.Ground.GetHeightAt(centerPos);

					var edgePointsArray = shape.GetEdgePoints();
					if (edgePointsArray.Length > 0)
					{
						var maxDistance = 0f;
						foreach (var point in edgePointsArray)
						{
							var distance = (float)center.GetDistance(point);
							if (distance > maxDistance)
								maxDistance = distance;
						}

						var splashType = SplashType.Circle;
						var height = maxDistance;
						var width = 0f;

						Send.ZC_START_RANGE_PREVIEW(map, 0, uniqueName, (TimeSpan)duration, splashType, centerPos, Direction.Zero, height, width);
					}
				}
			}
		}

		/// <summary>
		/// Temporarily places a monster at the given position.
		/// </summary>
		/// <param name="map"></param>
		/// <param name="pos"></param>
		/// <param name="duration"></param>
		public static void ShowPosition(Map map, Position pos, TimeSpan? duration = null)
		{
			if (duration == null)
				duration = TimeSpan.FromSeconds(5);

			var monster = new Mob(10005);
			monster.Faction = FactionType.Neutral;
			monster.Position = pos;
			monster.DisappearTime = DateTime.Now.Add((TimeSpan)duration);
			map.AddMonster(monster);
		}

		/// <summary>
		/// Temporarily places monsters at list of positions.
		/// </summary>
		/// <param name="map"></param>
		/// <param name="positionList"></param>
		/// <param name="duration"></param>
		public static void ShowPositions(Map map, List<Position> positionList, TimeSpan? duration = null)
		{
			foreach (var position in positionList)
			{
				Debug.ShowPosition(map, position, duration);
			}
		}

		/// <summary>
		/// Announces the skill being used by a mob via chat message.
		/// </summary>
		/// <param name="caster"></param>
		/// <param name="skill"></param>
		public static void MobSkillAnnounce(ICombatEntity caster, Skill skill)
		{
			if (!MobSkillAnnounceEnabled)
				return;

			Send.ZC_CHAT(caster, "Watch out! I'm using {0}!", skill.Data.ClassName);
		}

		/// <summary>
		/// Creates an image of the map's ground and saves it to the given
		/// file path to help visualize potential problems.
		/// </summary>
		public static void DrawMap(
			string filePath,
			Map map,
			float scale = 1.0f,
			float rotateAngle = 0)
		{
			var drawBorderBoxes = false;
			var drawCellsColored = false;
			var drawTriangles = false;
			var drawSpawners = false;

			const int borderBoxColorOffset = 0x30;
			const int imageMarginSize = 100;

			if (!float.IsFinite(scale) || scale <= 0)
				throw new ArgumentOutOfRangeException(nameof(scale));

			if (!float.IsFinite(rotateAngle))
				throw new ArgumentOutOfRangeException(nameof(rotateAngle));

			var mapClassName = map.Data.ClassName;
			var groundData = ZoneServer.Instance.Data.GroundDb.Find(mapClassName);

			if (groundData == null)
				throw new InvalidOperationException(
					$"Ground data not found for map '{mapClassName}'.");

			var vertices = groundData.Vertices;
			var triangles = groundData.Triangles;
			var polygons = groundData.Cells;

			if (!vertices.Any())
				throw new InvalidOperationException(
					$"Map '{mapClassName}' has no ground vertices.");

			var left = (int)Math.Floor(vertices.Min(a => a.X));
			var right = (int)Math.Ceiling(vertices.Max(a => a.X));
			var bottom = (int)Math.Floor(vertices.Min(a => a.Y));
			var top = (int)Math.Ceiling(vertices.Max(a => a.Y));

			var width = right - left + imageMarginSize * 2;
			var height = top - bottom + imageMarginSize * 2;

			var offsetX = -left + imageMarginSize;
			var offsetY = -bottom + imageMarginSize;

			using var image = new Image<Rgba32>(
				width,
				height,
				Color.Transparent.ToPixel<Rgba32>());

			image.Mutate(ctx => ctx.Paint(canvas =>
			{
				// Draw ground polygons.
				foreach (var polygon in polygons)
				{
					var r = GameRandom.Get().Next(0x77, 0xDD);
					var g = GameRandom.Get().Next(0x77, 0xDD);
					var b = GameRandom.Get().Next(0x77, 0xDD);

					var color = drawCellsColored
						? Color.FromPixel(new Rgba32(
							(byte)r, (byte)g, (byte)b))
						: Color.FromPixel(new Rgba32(207, 181, 118));

					var points = polygon.Vertices
						.Select(a => new PointF(
							a.X + offsetX,
							height - (offsetY + a.Y)))
						.ToArray();

					if (points.Length < 3)
						continue;

					canvas.Fill(
						Brushes.Solid(color),
						new Polygon(points));

					// Draw cell bounding boxes.
					if (drawBorderBoxes)
					{
						var minX = points.Min(a => a.X);
						var maxX = points.Max(a => a.X);
						var minY = points.Min(a => a.Y);
						var maxY = points.Max(a => a.Y);

						var borderColor = Color.FromPixel(new Rgba32(
							(byte)(r - borderBoxColorOffset),
							(byte)(g - borderBoxColorOffset),
							(byte)(b - borderBoxColorOffset)));

						var border = new Polygon(new PointF[]
						{
					new PointF(minX, minY),
					new PointF(maxX, minY),
					new PointF(maxX, maxY),
					new PointF(minX, maxY)
						});

						canvas.Draw(
							Pens.Solid(borderColor),
							border);
					}
				}

				// Draw ground triangles.
				if (drawTriangles)
				{
					var pen = Pens.Solid(Color.Black);

					foreach (var triangle in triangles)
					{
						var points = triangle.Vertices
							.Select(a => new PointF(
								a.X + offsetX,
								height - (offsetY + a.Y)))
							.ToArray();

						if (points.Length < 3)
							continue;

						canvas.Draw(pen, new Polygon(points));
					}
				}

				// Draw monster spawn areas.
				if (drawSpawners)
				{
					var brush = Brushes.Solid(
						Color.FromPixel(new Rgba32(255, 0, 0, 128)));

					var pen = Pens.Solid(
						Color.FromPixel(new Rgba32(0, 255, 255, 255)));

					var spawnAreasList =
						ZoneServer.Instance.World.GetSpawnAreas();

					foreach (var collection in spawnAreasList)
					{
						var spawnAreas = collection.GetAllOnMap(map);

						foreach (var spawnArea in spawnAreas)
						{
							var points = spawnArea.Area.GetEdgePoints()
								.Select(a => new PointF(
									a.X + offsetX,
									height - (offsetY + a.Y)))
								.ToArray();

							if (points.Length < 3)
								continue;

							var shape = new Polygon(points);

							canvas.Fill(brush, shape);
							canvas.Draw(pen, shape);
						}
					}
				}
			}));

			// Apply rotation.
			if (rotateAngle != 0)
			{
				image.Mutate(ctx => ctx.Rotate(rotateAngle));
			}

			// Apply scaling.
			if (scale != 1.0f)
			{
				var newWidth = Math.Max(1, (int)(image.Width * scale));
				var newHeight = Math.Max(1, (int)(image.Height * scale));

				image.Mutate(ctx => ctx.Resize(newWidth, newHeight));
			}

			// Ensure the output directory exists.
			filePath = Path.GetFullPath(filePath);

			var folderPath = Path.GetDirectoryName(filePath);

			if (!string.IsNullOrEmpty(folderPath))
				Directory.CreateDirectory(folderPath);

			image.Save(filePath, new PngEncoder());
		}
	}
}
