using System;

namespace Melia.Zone.World.Maps
{
	/// <summary>
	/// Information about a player's exploration progress on a map.
	/// </summary>
	public class RevealedMap
	{
		/// <summary>
		/// Gets or sets the class id of the map.
		/// </summary>
		public int MapId { get; }

		/// <summary>
		/// Gets or sets an array of 128 bytes where each bit represents an
		/// explored sector of a map.
		/// </summary>
		public byte[] Explored { get; private set; }

		/// <summary>
		/// Gets or sets the percentage of the entire map that has been revealed.
		/// </summary>
		public float Percentage { get; private set; }

		/// <summary>
		/// Creates new instance.
		/// </summary>
		/// <param name="mapId"></param>
		/// <param name="explored"></param>
		/// <param name="percentage"></param>
		public RevealedMap(int mapId, byte[] explored, float percentage)
		{
			this.MapId = mapId;
			this.Explored = Normalize(explored);
			this.Percentage = percentage;
		}

		/// <summary>
		/// Size of the exploration bitmap the client expects for every map.
		/// </summary>
		public const int ExploredSize = 128;

		/// <summary>
		/// Updates a revealed map.
		/// </summary>
		/// <param name="explored"></param>
		/// <param name="percentage"></param>
		public void Update(byte[] explored, float percentage)
		{
			if (this.Percentage < percentage)
				this.Percentage = percentage;

			// Exploration is never lost, so the bits are merged instead of
			// replaced. The client may send a bitmap that only covers what
			// it saw this session (e.g. after its fog data was reset), and
			// the legacy percentage-only packet sends no bitmap at all;
			// overwriting with either used to wipe the stored progress.
			if (explored == null || explored.Length == 0)
				return;

			var merged = Normalize(this.Explored);
			for (var i = 0; i < merged.Length && i < explored.Length; ++i)
				merged[i] |= explored[i];

			this.Explored = merged;
		}

		/// <summary>
		/// Returns a copy of the bitmap with exactly the size the client
		/// expects. A shorter entry in the reveal list shifts every entry
		/// after it, fogging all following maps on the client.
		/// </summary>
		/// <param name="explored"></param>
		private static byte[] Normalize(byte[] explored)
		{
			var result = new byte[ExploredSize];
			if (explored != null)
				Array.Copy(explored, result, Math.Min(explored.Length, ExploredSize));

			return result;
		}
	}
}
