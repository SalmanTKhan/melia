//--- Melia Script ----------------------------------------------------------
// Spawn Looks
//--- Description -----------------------------------------------------------
// The poses and effects the original spawn data (xml_mongen ArgStr
// "Anim/..." and "AttachEffect/...") gives an NPC, so a sitting prisoner
// sits and a sealed statue keeps its glow. Found with
// tools/quest_audit/quest_audit.py looks.
//---------------------------------------------------------------------------

using Melia.Shared.Game.Const;
using Melia.Zone.World.Actors.Effects;
using Melia.Zone.World.Actors.Monsters;

public static class SpawnLookExtensions
{
	/// <summary>
	/// Makes the NPC show the given animation to everyone who sees it,
	/// instead of its default standing pose.
	/// </summary>
	/// <param name="npc"></param>
	/// <param name="animationName"></param>
	/// <returns></returns>
	public static Npc WithSpawnAnimation(this Npc npc, string animationName)
	{
		// Held on its last frame, as a one-off animation otherwise falls
		// back to the default pose once it played through.
		npc?.AddEffect(new PlayAnimationEffect(animationName, true));
		return npc;
	}

	/// <summary>
	/// Attaches the given effect to the NPC for everyone who sees it.
	/// </summary>
	/// <param name="npc"></param>
	/// <param name="effectName"></param>
	/// <param name="scale"></param>
	/// <param name="location"></param>
	/// <returns></returns>
	public static Npc WithSpawnEffect(this Npc npc, string effectName, float scale = 1, EffectLocation location = EffectLocation.Bottom)
	{
		npc?.AddEffect(new AttachEffect(effectName, scale, location));
		return npc;
	}
}
