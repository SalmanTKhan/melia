//--- Melia Script ----------------------------------------------------------
// The Soul Pot
//--- Description -----------------------------------------------------------
// The Soul Pot takes in the Medakia that are lured to it.
//---------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Melia.Shared.Game.Const;
using Melia.Shared.World;
using Melia.Zone.Scripting;
using Melia.Zone.World.Actors;
using Melia.Zone.World.Actors.Characters;
using Melia.Zone.World.Quests;
using Melia.Zone.World.Tracks;
using static Melia.Zone.Scripting.Shortcuts;

[TrackScript("ZACHA5F_MQ_03_TRACK")]
public class Zacha5fMq03Track : TrackScript
{
	private const int PotQuestId = 8390;
	private const int SoulsNeeded = 3;
	private const float PotRange = 60;

	private readonly static Position PotPosition = new Position(-2498.63f, 334.14f, -2598.34f);

	protected override void Load()
	{
		SetId("ZACHA5F_MQ_03_TRACK");
	}

	public override IActor[] OnStart(Character character, Track track)
	{
		base.OnStart(character, track);

		var actors = new List<IActor>();

		character.Movement.MoveTo(new Position(-2674.49f, 332.09f, -2513.34f));

		// Nothing attacks the pot in the original; it only stands there
		// and takes in souls.
		var pot = AddTrackActor(character, 47258, -2498.63, 334.14, -2598.34, 0, new TrackActorSpec { Ai = "MON_DUMMY", Faction = FactionType.Our_Forces, Level = 95, Name = L("Soul Pot") });
		pot.SetHittable(false);

		actors.Add(pot);
		actors.Add(character);

		return actors.ToArray();
	}

	/// <summary>
	/// Starts the Medakia that fill the pot and the Rusrats in the way.
	/// </summary>
	private static void StartMinigame(Character character, Track track)
	{
		var game = new TrackMinigame(character, track);
		var souls = 0;

		game.Stage("victim")
			.Monster(400821, -2666.07, 334.14, -2595.56, 0, respawnSeconds: 12)
			.Monster(400821, -2334.12, 334.14, -2606.14, 0, respawnSeconds: 12)
			.On(s => souls < SoulsNeeded, s =>
			{
				// As the pot's own AI in the original: a living Medakia
				// within range is taken in and counts. Killing it doesn't.
				foreach (var medakia in s.Living(0).Concat(s.Living(1)).ToList())
				{
					if (souls >= SoulsNeeded || medakia.Position.Get2DDistance(PotPosition) > PotRange)
						continue;

					souls++;
					medakia.PlayEffect("F_burstup015_blue", 1f);
					medakia.Kill(null);

					foreach (var member in s.Game.Members.ToList())
					{
						member.ServerMessage(LF("The Soul Pot took in a Medakia. ({0} / {1})", souls, SoulsNeeded));
						member.Quests.AddObjectiveProgress(new QuestId(PotQuestId), "placePot");
					}
				}
			});

		game.Stage("mon")
			.Monster(400801, -2514.76, 334.14, -2393.37, 0)
			.Monster(400801, -2316.27, 334.14, -2610.44, 0)
			.Monster(400801, -2510.19, 334.14, -2811.27, 0)
			.Monster(400801, -2705.45, 334.14, -2601.86, 0)
			.On(s => s.Elapsed >= 10, s => s.Game.StartStage("victim"))
			.On(s => s.Alive(0) <= 0, s => s.Spawn(0, 1), 8)
			.On(s => s.Alive(1) <= 0, s => s.Spawn(1, 1), 8)
			.On(s => s.Alive(2) <= 0, s => s.Spawn(2, 1), 8)
			.On(s => s.Alive(3) <= 0, s => s.Spawn(3, 1), 8);

		game.Start("mon");
	}

	public override async Task OnProgress(Character character, Track track, int frame)
	{
		switch (frame)
		{
			case 7:
				StartMinigame(character, track);
				break;
			case 10:
				CreateBattleBoxInLayer(character, track);
				break;
		}

		await base.OnProgress(character, track, frame);
	}
}
