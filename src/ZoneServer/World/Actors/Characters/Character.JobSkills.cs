// ===================================================================
// CharacterJobSkills.cs - Job, skill, and ability management
// ===================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using Melia.Shared.Data.Database;
using Melia.Shared.Game.Const;
using Melia.Shared.Game.Properties;
using Melia.Shared.Database;
using Melia.Zone.Events.Arguments;
using Melia.Zone.Network;
using Melia.Zone.Scripting;
using Melia.Zone.Skills;
using Melia.Zone.World.Actors.Characters.Components;
using Melia.Zone.World.Actors.CombatEntities.Components;
using Melia.Shared.Util;

namespace Melia.Zone.World.Actors.Characters
{
	public partial class Character
	{
		/// <summary>
		/// Permanent variable holding the extra skill points every job gets.
		/// </summary>
		public const string BonusSkillPointsVarName = "Melia.Jobs.BonusSkillPoints";

		/// <summary>
		/// Permanent variable holding the job EXP that was freed up by rank
		/// resets and has yet to be spent on advancing again.
		/// </summary>
		public const string BankedJobExpVarName = "Melia.Jobs.BankedExp";

		/// <summary>
		/// Permanent variable holding the job the player chose to be shown
		/// as.
		/// </summary>
		public const string RepresentationJobVarName = "Melia.Jobs.Representation";

		/// <summary>
		/// Abilities that are granted on job advancements, but aren't part
		/// of the ability tree. See character_adv.cs.
		/// </summary>
		private static readonly HashSet<AbilityId> JobGrantedAbilities = new()
		{
			AbilityId.BowMaster0, AbilityId.CompanionRide, AbilityId.Illusionist33,
			AbilityId.Peltasta6, AbilityId.Rapier, AbilityId.Spear, AbilityId.THMace,
			AbilityId.THSpear, AbilityId.THStaff, AbilityId.THSword,
			AbilityId.Vanquisher0, AbilityId.WingedHussars0,
		};

		/// <summary>
		/// Skills that are granted on job advancements, but aren't part of
		/// the skill tree. See character_adv.cs.
		/// </summary>
		private static readonly HashSet<SkillId> JobGrantedSkills = new()
		{
			SkillId.Arquebusier_ArquebusierWeapon, SkillId.Binatio_Attack,
			SkillId.Centurion_SummonCart, SkillId.Common_MusketAttack,
			SkillId.DoubleBullet_Attack, SkillId.DoubleGun_Attack,
			SkillId.Featherfoot_Bloodtransfusion, SkillId.Featherfoot_Curseofblood,
			SkillId.Illusionist_Decoy, SkillId.Keraunos_ElectricCurrent,
			SkillId.Lama_Avoid, SkillId.Lama_Fist, SkillId.Lama_Kick,
			SkillId.Lama_Lamadash, SkillId.Lama_Relax, SkillId.Lycan_Half_Attack,
			SkillId.Muleta_Attack, SkillId.Sadhu_EctoplasmAttack,
			SkillId.SpearMaster_Attack, SkillId.SpearMaster_Attack_TH,
			SkillId.SpearMaster_StanceChange, SkillId.Vulture_Attack_Archer,
			SkillId.Vulture_Attack_Scout, SkillId.Vulture_Attack_Wizard,
			SkillId.Warrior_Guard,
		};

		/// <summary>
		/// Returns the job the character is shown as, which is the active
		/// job unless the player chose another one they have.
		/// </summary>
		public JobId RepresentationJobId
		{
			get
			{
				var jobId = (JobId)this.Variables.Perm.GetInt(RepresentationJobVarName, 0);
				return this.Jobs.Has(jobId) ? jobId : this.JobId;
			}
		}

		/// <summary>
		/// Sets the job the character is shown as, without changing the
		/// job that's being played.
		/// </summary>
		/// <param name="jobId"></param>
		public void SetRepresentationJob(JobId jobId)
			=> this.Variables.Perm.SetInt(RepresentationJobVarName, (int)jobId);

		#region Job & Skill Management
		/// <summary>
		/// Increases character's job level by the given amount. Returns the amount of levels actually gained.
		/// </summary>
		public int JobLevelUp(int amount)
		{
			if (amount < 1)
				throw new ArgumentException("Amount can't be lower than 1.");

			if (this.Job.Level == this.Job.MaxLevel)
				return 0;

			if (this.Job.Level + amount > this.Job.MaxLevel)
				amount = this.Job.MaxLevel - this.Job.Level;

			var prevLevel = this.Job.Level;
			var prevDisplayExp = this.Job.DisplayExp;

			this.Job.TotalExp = ZoneServer.Instance.Data.ExpDb.GetNextTotalJobExp(this.Jobs.GetJobRank(this.JobId), prevLevel + amount - 1);

			var levelsGained = (this.Job.Level - prevLevel);

			Send.ZC_JOB_EXP_UP(this, this.Job.DisplayExp - prevDisplayExp);

			if (levelsGained > 0)
				this.FinishJobLevelChange(levelsGained);

			return levelsGained;
		}

		/// <summary>
		/// Modifies skill points for job, heals character (if leveling up), and notifies client about the job level change.
		/// </summary>
		private void FinishJobLevelChange(int amount)
		{
			if (amount == 0)
				return;

			this.Jobs.ModifySkillPoints(this.JobId, amount);

			if (amount > 0)
			{
				this.FullHeal();
				this.Tutorials.CheckJobChangeAvailable();
			}

			Send.ZC_OBJECT_PROPERTY(this);
			Send.ZC_NORMAL.UpdateSkillUI(this);
			this.AddonMessage("NOTICE_Dm_levelup_skill", "!@#$Auto_KeulLeSeu_LeBeli_SangSeungHayeossSeupNiDa#@!", 3);
			this.PlayEffect("F_pc_joblevel_up", 3);
			Send.ZC_SKILL_LIST(this);

			if (ZoneServer.Instance.Conf.World.ClassCircleSystem && this.Job.Circle < JobCircle.Third && this.Job.Level >= this.Job.MaxLevel && this.Jobs.GetJobRank(this.JobId) > 1)
				this.AddonMessage(Melia.Shared.Game.Const.AddonMessage.START_JOB_CHANGE);
		}

		/// <summary>
		/// Decreases character's job level by the given amount. Returns the amount of levels actually lost.
		/// </summary>
		public int JobLevelDown(int amount)
		{
			if (amount < 1)
				throw new ArgumentException("Amount can't be lower than 1.");

			if (this.Job.Level == 1)
				return 0;

			if (this.Job.Level - amount < 1)
				amount = this.Job.Level - 1;

			var prevLevel = this.Job.Level;

			var newLevel = prevLevel - amount;
			if (newLevel < 1)
				newLevel = 1;

			this.Job.TotalExp = ZoneServer.Instance.Data.ExpDb.GetNextTotalJobExp(this.Jobs.GetJobRank(this.JobId), newLevel - 1);

			var levelsLost = prevLevel - this.Job.Level;

			if (levelsLost > 0)
				this.FinishJobLevelChange(-levelsLost);

			return levelsLost;
		}

		/// <summary>
		/// Modifies the character's ability points by the given amount and updates the client.
		/// </summary>
		public int ModifyAbilityPoints(int amount)
		{
			var abilityPoints = int.Parse(this.Properties.GetString(PropertyName.AbilityPoint));
			abilityPoints += amount;
			this.Properties.SetString(PropertyName.AbilityPoint, abilityPoints.ToString());

			Send.ZC_CUSTOM_COMMANDER_INFO(this, CommanderInfoType.AbilityPoints, abilityPoints);
			this.AddonMessage(Shared.Game.Const.AddonMessage.UPDATE_ABILITY_POINT);

			return abilityPoints;
		}

		/// <summary>
		/// Resets the character's skills, returning all spent points.
		/// </summary>
		public void ResetSkills()
		{
			var commonSkillChanged = false;

			foreach (var skill in this.Skills.GetList())
			{
				var skillTree = ZoneServer.Instance.Data.SkillTreeDb.Find(skillTree => skillTree.SkillId == skill.Id);
				if (skillTree == null)
					continue;

				if (skill.LevelByDB > 0)
				{
					var gemLevel = skill.Properties.GetFloat(PropertyName.GemLevel_BM, 0);
					if (gemLevel > 0)
					{
						skill.LevelByDB = 0;
						skill.IsCommon = true;
						skill.Properties.InvalidateAll();
						Send.ZC_OBJECT_PROPERTY(this.Connection, skill);
						commonSkillChanged = true;
					}
					else
					{
						this.Skills.Remove(skill.Id);
					}
				}
			}

			// The effective level is exactly how many points the job has
			// earned, since every circle grants one on entry plus one per
			// level up.
			foreach (var job in this.Jobs.GetList())
			{
				job.SetSkillPoints(job.EffectiveLevel + this.GetBonusSkillPoints());
			}

			this.Inventory.RefreshGemSkills();

			if (commonSkillChanged)
			{
				Send.ZC_SKILL_LIST(this);
				Send.ZC_COMMON_SKILL_LIST(this);
				Send.ZC_NORMAL.UpdateSkillUI(this);
			}
		}

		/// <summary>
		/// Resets the character's skills, returning all spent points.
		/// </summary>
		public void ResetSkills(JobId jobId)
		{
			if (!this.Jobs.TryGet(jobId, out var job))
				return;

			var commonSkillChanged = false;

			foreach (var skill in this.Skills.GetList())
			{
				var skillTree = ZoneServer.Instance.Data.SkillTreeDb.Find(skillTree => skillTree.JobId == jobId && skillTree.SkillId == skill.Id);
				if (skillTree == null)
					continue;

				if (skill.LevelByDB > 0)
				{
					var gemLevel = skill.Properties.GetFloat(PropertyName.GemLevel_BM, 0);
					if (gemLevel > 0)
					{
						skill.LevelByDB = 0;
						skill.IsCommon = true;
						skill.Properties.InvalidateAll();
						Send.ZC_OBJECT_PROPERTY(this.Connection, skill);
						commonSkillChanged = true;
					}
					else
					{
						this.Skills.Remove(skill.Id);
					}
				}
			}

			job.SetSkillPoints(job.EffectiveLevel + this.GetBonusSkillPoints());

			this.Inventory.RefreshGemSkills();

			if (commonSkillChanged)
			{
				Send.ZC_SKILL_LIST(this);
				Send.ZC_COMMON_SKILL_LIST(this);
				Send.ZC_NORMAL.UpdateSkillUI(this);
			}
		}

		/// <summary>
		/// Resets the character's learned abilities, removing all job-specific
		/// abilities from the ability tree and refunding spent ability points.
		/// </summary>
		public void ResetAbilities()
		{
			var totalRefund = 0;
			var jobIds = this.Jobs.GetList().Select(j => j.Id).ToHashSet();

			foreach (var ability in this.Abilities.GetList())
			{
				AbilityTreeData treeData = null;
				foreach (var jobId in jobIds)
				{
					treeData = ZoneServer.Instance.Data.AbilityTreeDb.Find(jobId, ability.Id);
					if (treeData != null)
						break;
				}

				if (treeData == null)
					continue;

				var abilityData = ZoneServer.Instance.Data.AbilityDb.Find(ability.Id);
				if (abilityData == null)
					continue;

				totalRefund += this.GetAbilityRefund(ability, abilityData, treeData);
				this.Abilities.Remove(ability.Id);
			}

			if (totalRefund > 0)
				this.ModifyAbilityPoints(totalRefund);
		}

		/// <summary>
		/// Removes the abilities learned through the given job and refunds
		/// their cost, keeping those another of the character's jobs grants.
		/// </summary>
		/// <param name="jobId"></param>
		public void ResetAbilities(JobId jobId)
		{
			var totalRefund = 0;
			var otherJobIds = this.Jobs.GetList().Select(j => j.Id).Where(id => id != jobId).ToList();

			foreach (var ability in this.Abilities.GetList())
			{
				var treeData = ZoneServer.Instance.Data.AbilityTreeDb.Find(jobId, ability.Id);
				if (treeData == null)
					continue;

				if (otherJobIds.Any(id => ZoneServer.Instance.Data.AbilityTreeDb.Find(id, ability.Id) != null))
					continue;

				var abilityData = ZoneServer.Instance.Data.AbilityDb.Find(ability.Id);
				if (abilityData == null)
					continue;

				totalRefund += this.GetAbilityRefund(ability, abilityData, treeData);
				this.Abilities.Remove(ability.Id);
			}

			if (totalRefund > 0)
				this.ModifyAbilityPoints(totalRefund);
		}

		/// <summary>
		/// Returns the ability points spent on the given ability's levels.
		/// </summary>
		/// <param name="ability"></param>
		/// <param name="abilityData"></param>
		/// <param name="treeData"></param>
		/// <returns></returns>
		private int GetAbilityRefund(Ability ability, AbilityData abilityData, AbilityTreeData treeData)
		{
			if (!treeData.HasPriceTimeScript)
				return 0;

			if (!ScriptableFunctions.AbilityPrice.TryGet(treeData.PriceTimeScript, out var priceTimeFunc))
				return 0;

			var refund = 0;
			for (var i = 1; i <= ability.Level; i++)
			{
				priceTimeFunc(this, abilityData, i, treeData.MaxLevel, out var price, out _);
				refund += price;
			}

			return refund;
		}

		/// <summary>
		/// Sets and returns the currently correct stance, based on equipment. Does not update client.
		/// </summary>
		public int UpdateStance()
		{
			var jobId = this.JobId;
			var riding = false;
			var rightHand = this.Inventory.GetItem(EquipSlot.RightHand).Data.EquipType1;
			var leftHand = this.Inventory.GetItem(EquipSlot.LeftHand).Data.EquipType1;

			if (leftHand == EquipType.Trinket)
				leftHand = EquipType.None;

			this.Stance = ZoneServer.Instance.Data.StanceConditionDb.FindStanceId(jobId, riding, rightHand, leftHand);
			return this.Stance;
		}

		/// <summary>
		/// Changes the character's job with default circle and skill points for normal advancement.
		/// </summary>
		public void ChangeJob(JobId jobId)
		{
			this.ChangeJob(jobId, JobCircle.First, skillPoints: 1 + this.GetBonusSkillPoints(), playEffect: true);
			this.ApplyBankedJobExp();
		}

		/// <summary>
		/// Returns the job EXP left over from rank resets.
		/// </summary>
		/// <returns></returns>
		public long GetBankedJobExp()
			=> this.Variables.Perm.GetLong(BankedJobExpVarName, 0);

		/// <summary>
		/// Moves banked job EXP into the active job, up to the job's cap,
		/// and grants the resulting level ups.
		/// </summary>
		public void ApplyBankedJobExp()
		{
			var job = this.Job;
			var banked = this.GetBankedJobExp();
			if (job == null || banked <= 0)
				return;

			var amount = Math.Min(banked, job.TotalMaxExp - job.TotalExp);
			if (amount <= 0)
				return;

			var prevLevel = job.Level;
			var prevDisplayExp = job.DisplayExp;

			job.TotalExp += amount;

			if (banked > amount)
				this.Variables.Perm.SetLong(BankedJobExpVarName, banked - amount);
			else
				this.Variables.Perm.Remove(BankedJobExpVarName);

			Send.ZC_JOB_EXP_UP(this, job.DisplayExp - prevDisplayExp);

			this.FinishJobLevelChange(job.Level - prevLevel);
		}

		/// <summary>
		/// Returns the job EXP the character spent on its ranks past the
		/// base job, including the circles it already completed.
		/// </summary>
		/// <param name="baseJob"></param>
		/// <returns></returns>
		private long GetAdvancedJobExp(Job baseJob)
		{
			var advancedJobs = this.Jobs.GetList().Where(a => a.Id != baseJob.Id).ToList();
			var result = advancedJobs.Sum(a => a.TotalExp);

			if (!ZoneServer.Instance.Conf.World.ClassCircleSystem)
				return result;

			// A job's EXP restarts with every circle, so the ranks no job
			// sits on anymore are circles that were maxed and left behind.
			var heldRanks = advancedJobs.Select(a => this.Jobs.GetJobRank(a.Id)).ToHashSet();
			var maxLevel = advancedJobs.Max(a => a.MaxLevel);

			for (var rank = 2; rank <= this.Jobs.GetCurrentRank(); ++rank)
			{
				if (!heldRanks.Contains(rank))
					result += ZoneServer.Instance.Data.ExpDb.GetNextTotalJobExp(rank, Math.Max(1, maxLevel - 1));
			}

			return result;
		}

		/// <summary>
		/// Removes all jobs and circles past the character's base job,
		/// resets skills and abilities, and banks the job EXP for advancing
		/// again. Returns false if there was nothing to reset.
		/// </summary>
		/// <remarks>
		/// The client can't remove jobs at run-time, so the player needs to
		/// log in again afterwards. See <see cref="SaveAndMoveToBarracks"/>.
		/// </remarks>
		/// <returns></returns>
		public bool ResetRank()
		{
			// The list is ordered by selection date, and the base job is
			// always the first one a character gets.
			var jobs = this.Jobs.GetList();
			if (jobs.Length <= 1)
				return false;

			var baseJob = jobs[0];
			var removedJobIds = jobs.Skip(1).Select(a => a.Id).ToHashSet();

			this.Variables.Perm.SetLong(BankedJobExpVarName, this.GetBankedJobExp() + this.GetAdvancedJobExp(baseJob));

			// End everything that depends on the jobs while they're still
			// there for the handlers to work with.
			var removedSkillIds = ZoneServer.Instance.Data.SkillTreeDb.Entries
				.Where(a => removedJobIds.Contains(a.JobId))
				.Select(a => a.SkillId)
				.Concat(JobGrantedSkills)
				.ToHashSet();

			this.RemoveBuff(BuffId.RidingCompanion);
			this.Components.Get<BuffComponent>()?.RemoveAll(a => a.Caster == this && removedSkillIds.Contains(a.SkillId));
			this.Summons.RemoveAllSummons();

			// Refunds are looked up by job, so this has to come before the
			// jobs are removed.
			this.ResetAbilities();

			foreach (var jobId in removedJobIds)
				this.Jobs.RemoveSilent(jobId);

			baseJob.Rank = 1;
			baseJob.Circle = JobCircle.First;

			this.JobId = baseJob.Id;
			this.Properties.SetFloat(PropertyName.Job, (int)baseJob.Id);
			this.Variables.Perm.Remove("JobAdvancement");
			this.Variables.Perm.Remove(RepresentationJobVarName);

			this.ResetSkills();

			foreach (var skill in this.Skills.GetList())
			{
				if (JobGrantedSkills.Contains(skill.Id) && !skill.IsEquipSkill && !skill.IsItemSkill)
					this.Skills.Remove(skill.Id);
			}

			foreach (var abilityId in JobGrantedAbilities)
				this.Abilities.Remove(abilityId);

			// Some of the removed ones, as well as skills on the base job's
			// tree, are among the defaults of certain classes.
			InitCommon(this);

			switch (this.JobClass)
			{
				case JobClass.Swordsman: InitSwordsman(this); break;
				case JobClass.Wizard: InitWizard(this); break;
				case JobClass.Archer: InitArcher(this); break;
				case JobClass.Cleric: InitCleric(this); break;
				case JobClass.Scout: InitScout(this); break;
			}

			this.UpdateStance();
			this.InvalidateProperties();
			this.Connection?.Party?.UpdateMemberJobs(this);

			return true;
		}

		/// <summary>
		/// Saves the character and sends the player back to the character
		/// selection.
		/// </summary>
		/// <remarks>
		/// The save can't be left to the disconnect, because the login on
		/// the barracks invalidates the session key it depends on.
		/// </remarks>
		public void SaveAndMoveToBarracks()
		{
			var conn = this.Connection;

			this.CancelOutOfBody();

			this.SavedForWarp = true;
			ZoneServer.Instance.Database.SavePlayerData(this, conn.Account);
			ZoneServer.Instance.Database.UpdateLoginState(conn.Account.Id, 0, LoginState.LoggedOut);

			Send.ZC_SAVE_INFO(conn);
			Send.ZC_MOVE_BARRACK(conn);
		}

		/// <summary>
		/// Returns the extra skill points every job of the character has on
		/// top of the ones its levels grant.
		/// </summary>
		/// <returns></returns>
		public int GetBonusSkillPoints()
			=> this.Variables.Perm.GetInt(BonusSkillPointsVarName, 0);

		/// <summary>
		/// Changes the character's job with specified circle and skill points.
		/// </summary>
		public void ChangeJob(JobId jobId, JobCircle circle, int skillPoints, bool playEffect = true)
		{
			var newJob = new Job(this, jobId, circle, skillPoints);
			newJob.AdvancementDate = GameClock.LocalNow;

			if (playEffect)
				this.PlayEffect("F_pc_class_change");

			this.JobId = jobId;
			this.Jobs.Add(newJob);

			this.Tutorials.CheckJobAdvancement(jobId);

			ZoneServer.Instance.ServerEvents.PlayerAdvancedJob.Raise(new PlayerEventArgs(this));

			this.Variables.Perm.Remove("JobAdvancement");
		}

		/// <summary>
		/// Updates character skills/abilities based on class.
		/// </summary>
		private void UpdateCharacter(Character character)
		{
			if (character.JobClass == JobClass.Cleric)
			{
				if (Feature.IsEnabled("GuardingClerics"))
					LearnSkill(character, SkillId.Warrior_Guard);
			}
		}
		#endregion

		#region Job Initializers
		/// <summary>
		/// Gives the character the skills and abilities shared by all
		/// job classes.
		/// </summary>
		protected static void InitCommon(Character character)
		{
			LearnSkill(character, SkillId.Default);
			LearnCommonSkill(character, SkillId.Common_shovel);
			LearnCommonSkill(character, SkillId.Common_otlflag);
			LearnCommonSkill(character, SkillId.Common_dumbbell);
			LearnCommonSkill(character, SkillId.Common_vuvuzela);
			LearnCommonSkill(character, SkillId.Common_snowspray);
			LearnCommonSkill(character, SkillId.Common_balloonpipe);

			LearnAbility(character, AbilityId.Cloth);
			LearnAbility(character, AbilityId.Leather);
			LearnAbility(character, AbilityId.Iron);
			LearnAbility(character, AbilityId.SwapWeapon);
		}

		/// <summary>
		/// Gives the character the default skills and abilities for the
		/// Swordsman class tree.
		/// </summary>
		protected static void InitSwordsman(Character character)
		{
			LearnSkill(character, SkillId.Normal_Attack);
			LearnSkill(character, SkillId.Normal_Attack_TH);
			LearnSkill(character, SkillId.Warrior_Guard);
			LearnSkill(character, SkillId.Pistol_Attack);
			LearnSkill(character, SkillId.Common_DaggerAries);

			LearnAbility(character, AbilityId.Sword);
			LearnAbility(character, AbilityId.Staff);
			LearnAbility(character, AbilityId.Mace);
		}

		/// <summary>
		/// Gives the character the default skills and abilities for the
		/// Wizard class tree.
		/// </summary>
		protected static void InitWizard(Character character)
		{
			LearnSkill(character, SkillId.Magic_Attack);
			LearnSkill(character, SkillId.Magic_Attack_TH);
			LearnSkill(character, SkillId.Common_DaggerAries);
			LearnSkill(character, SkillId.Common_StaffAttack);

			LearnAbility(character, AbilityId.Sword);
			LearnAbility(character, AbilityId.Staff);
			LearnAbility(character, AbilityId.Mace);
			LearnAbility(character, AbilityId.THStaff);
		}

		/// <summary>
		/// Gives the character the default skills and abilities for the
		/// Archer class tree.
		/// </summary>
		protected static void InitArcher(Character character)
		{
			LearnSkill(character, SkillId.Bow_Attack);
			LearnSkill(character, SkillId.CrossBow_Attack);
			LearnSkill(character, SkillId.Common_DaggerAries);
			LearnSkill(character, SkillId.Warrior_Guard);
			LearnSkill(character, SkillId.Pistol_Attack);
			LearnSkill(character, SkillId.Musket_Attack);
			LearnSkill(character, SkillId.Sword_Attack);
			LearnSkill(character, SkillId.Cannon_Normal_Attack);

			LearnAbility(character, AbilityId.THBow);
			LearnAbility(character, AbilityId.Bow);
		}

		/// <summary>
		/// Gives the character the default skills and abilities for the
		/// Cleric class tree.
		/// </summary>
		protected static void InitCleric(Character character)
		{
			LearnSkill(character, SkillId.Hammer_Attack);
			LearnSkill(character, SkillId.Hammer_Attack_TH);
			LearnSkill(character, SkillId.Common_DaggerAries);

			LearnAbility(character, AbilityId.Sword);
			LearnAbility(character, AbilityId.Staff);
			LearnAbility(character, AbilityId.Mace);
			LearnAbility(character, AbilityId.THMace);
			LearnAbility(character, AbilityId.Cleric36);
		}

		/// <summary>
		/// Gives the character the default skills and abilities for the
		/// Scout class tree.
		/// </summary>
		protected static void InitScout(Character character)
		{
			LearnSkill(character, SkillId.Normal_Attack);
			LearnSkill(character, SkillId.Normal_Attack_TH);
			LearnSkill(character, SkillId.Warrior_Guard);
			LearnSkill(character, SkillId.War_JustFrameAttack);
			LearnSkill(character, SkillId.War_JustFrameDagger);
			LearnSkill(character, SkillId.War_JustFramePistol);
			LearnSkill(character, SkillId.Pistol_Attack);
			LearnSkill(character, SkillId.Common_DaggerAries);

			LearnAbility(character, AbilityId.Sword);
		}

		/// <summary>
		/// Adds the skill to the character silently if they don't already
		/// have it and the skill exists in the database.
		/// </summary>
		protected static void LearnSkill(Character character, SkillId skillId)
		{
			if (character.Skills.Has(skillId) || !ZoneServer.Instance.Data.SkillDb.TryFind(skillId, out _))
				return;

			var skill = new Skill(character, skillId, 1);
			character.Skills.AddSilent(skill);
		}

		/// <summary>
		/// Adds the skill to the character silently as a common skill if they
		/// don't already have it and the skill exists in the database.
		/// Common skills appear in the common skills tab.
		/// </summary>
		protected static void LearnCommonSkill(Character character, SkillId skillId)
		{
			if (character.Skills.Has(skillId) || !ZoneServer.Instance.Data.SkillDb.TryFind(skillId, out _))
				return;

			var skill = new Skill(character, skillId, 1, isCommon: true);
			character.Skills.AddSilent(skill);
		}

		/// <summary>
		/// Adds the ability to the character silently if they don't already
		/// have it and the ability exists in the database.
		/// </summary>
		protected static void LearnAbility(Character character, AbilityId abilityId)
		{
			if (character.Abilities.Has(abilityId) || !ZoneServer.Instance.Data.AbilityDb.TryFind(abilityId, out _))
				return;

			var ability = new Ability(abilityId, 1);
			character.Abilities.AddSilent(ability);
		}
		#endregion
	}
}
