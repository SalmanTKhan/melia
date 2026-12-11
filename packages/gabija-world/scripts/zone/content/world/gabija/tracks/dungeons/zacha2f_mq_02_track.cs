//--- Melia Script ----------------------------------------------------------
// The stone lanterns of the second floor
//--- Description -----------------------------------------------------------
// A guardian turns on the lanterns it was built to keep lit.
//---------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Melia.Shared.Game.Const;
using Melia.Shared.World;
using Melia.Zone.Scripting;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Actors.Monsters;
using Melia.Zone.World.Tracks;
using static Melia.Zone.Scripting.Shortcuts;

[TrackScript("ZACHA2F_MQ_02_TRACK")]
public class Zacha2fMq02Track : TrackScript
{
	private const int QuestId = 20165;
	private const int LanternId = 47253;
	private const int DefenceSeconds = 120;

	protected override void Load()
	{
		SetId("ZACHA2F_MQ_02_TRACK");
	}

	public override IActor[] OnStart(Character character, Track track)
	{
		base.OnStart(character, track);

		var actors = new List<IActor>();

		character.Movement.MoveTo(new Position(-146.05f, 648.12f, -1431.69f));

		actors.Add(character);
		actors.Add(AddTrackActor(character, 47260, -188, 645, -1420, 0, new TrackActorSpec { Ai = "TrackWaitMonster" }));
		actors.Add(AddTrackActor(character, 47253, -210, 649, -882, 0, new TrackActorSpec { Ai = "MON_DUMMY", Faction = FactionType.Our_Forces, MaxHp = 150, Name = L("Royal Mausoleum Stone Lantern") }));
		actors.Add(AddTrackActor(character, 47253, 3, 649, -722, 0, new TrackActorSpec { Ai = "MON_DUMMY", Faction = FactionType.Our_Forces, MaxHp = 150, Name = L("Royal Mausoleum Stone Lantern") }));
		actors.Add(AddTrackActor(character, 47253, -208, 649, -566, 0, new TrackActorSpec { Ai = "MON_DUMMY", Faction = FactionType.Our_Forces, MaxHp = 150, Name = L("Royal Mausoleum Stone Lantern") }));
		actors.Add(AddTrackActor(character, 47253, -379, 649, -723, 0, new TrackActorSpec { Ai = "MON_DUMMY", Faction = FactionType.Our_Forces, MaxHp = 150, Name = L("Royal Mausoleum Stone Lantern") }));

		// The client spawns the lanterns with HPCount 150: they take 150
		// hits, each doing 1 damage, rather than having 150 HP.
		foreach (var lantern in actors.OfType<Mob>().Where(a => a.Id == LanternId))
			lantern.Properties.SetFloat(PropertyName.HPCount, 150);

		return actors.ToArray();
	}

	/// <summary>
	/// Starts the Echads that close in on the stone lanterns.
	/// </summary>
	private static void StartMinigame(Character character, Track track)
	{
		var game = new TrackMinigame(character, track);
		var lanterns = track.Actors?.OfType<Mob>().Where(a => a.Id == LanternId).ToArray() ?? new Mob[0];

		game.Stage("gen")
			.Monster(41275, -402.07, 648.12, -774.73, 0, respawnSeconds: 20)
			.Monster(41275, -371.64, 648.12, -590.2, 0, respawnSeconds: 20)
			.Monster(41275, -246.12, 648.12, -582.81, 0, respawnSeconds: 20)
			.Monster(41275, -137.19, 648.12, -547.76, 0, respawnSeconds: 20)
			.Monster(41275, 3.72, 648.12, -575.24, 0, respawnSeconds: 20)
			.Monster(41275, 59.68, 648.12, -671.92, 0, respawnSeconds: 20)
			.Monster(41275, 45.24, 648.12, -804.11, 0, respawnSeconds: 20)
			.Monster(41275, 9.21, 648.12, -905.03, 0, respawnSeconds: 20)
			.Monster(41275, -103.9, 648.12, -946.76, 0, respawnSeconds: 20)
			.Monster(41275, -243.55, 648.12, -925.15, 0, respawnSeconds: 20)
			.On(s => s.Elapsed >= DefenceSeconds - 60, s => character.ServerMessage(L("One minute left!")), 1)
			.On(s => s.Elapsed >= DefenceSeconds - 30, s => character.ServerMessage(L("30 seconds left!")), 1)
			.On(s => s.Elapsed >= DefenceSeconds - 10, s => character.ServerMessage(L("10 seconds left!")), 1)
			.On(s => lanterns.Any(a => a.IsDead), s =>
			{
				// As the original: a fallen lantern fails the quest, which
				// is retaken from the Guardian Stone Statue.
				s.Game.ClearStage("gen");
				character.ServerMessage(L("A Stone Lantern was destroyed. The defense has failed."));
				character.Quests.Abandon(QuestId);
			}, 1)
			.On(s => s.Elapsed >= DefenceSeconds && !lanterns.Any(a => a.IsDead), s =>
			{
				s.Game.ClearStage("gen");
				s.Game.CompleteObjective(QuestId, "protectLanterns");
			}, 1);

		game.Start("gen");
	}

	public override async Task OnProgress(Character character, Track track, int frame)
	{
		switch (frame)
		{
			case 3:
				StartMinigame(character, track);
				break;
			case 7:
				character.ServerMessage(L("Protect the Royal Mausoleum's Stone Lanterns for 2 minutes!"));
				break;
			case 19:
				CreateBattleBoxInLayer(character, track);
				SetTrackTendency(character, track);
				break;
		}

		await base.OnProgress(character, track, frame);
	}
}
