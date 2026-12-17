using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Ballistics;
using EFT.BufferZone;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Il2CppInterop.Runtime.Injection;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading;
using Il2CppSystem.Threading.Tasks;
using Il2CppSystems.Effects;
using JsonType;
using UnityEngine;

namespace Fika.Core.Main.ClientClasses;

public class FikaClientGameWorld : ClientLocalGameWorld
{
	private bool _insideBaseInitLevel;

	public FikaClientWorld FikaClientWorld { get; private set; }

	public Il2CppSystem.Collections.Generic.Dictionary<int, Turnable> TurnableDict => Turnables;

	public FikaClientGameWorld(nint pointer)
		: base(pointer)
	{
		ClassInjector.InvokeBaseConstructor<ClientLocalGameWorld>(this, System.Array.Empty<object>());
	}

	public FikaClientGameWorld()
		: this(ClassInjector.DerivedConstructorPointer<FikaClientGameWorld>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public static FikaClientGameWorld Create(GameObject gameObject, ObjectsFactory objectsFactory, EUpdateQueue updateQueue, Il2CppSystem.Nullable<MongoID> currentProfileId)
	{
		FikaClientGameWorld fikaClientGameWorld = gameObject.AddComponent<FikaClientGameWorld>();
		fikaClientGameWorld.ObjectsFactory = objectsFactory;
		fikaClientGameWorld._updateQueue = updateQueue;
		fikaClientGameWorld.SpeakerManager = gameObject.AddComponent<SpeakerManager>();
		fikaClientGameWorld.ExfiltrationController = new ExfiltrationController();
		fikaClientGameWorld.BufferZoneController = new BufferZoneController();
		fikaClientGameWorld.RaidDialogEntryController = new RaidDialogEntryController();
		RaidInteractionSync.Bind(fikaClientGameWorld);
		fikaClientGameWorld.CurrentProfileId = currentProfileId;
		fikaClientGameWorld.UnityTickListener = GameWorldUnityTickListener.Create(gameObject, fikaClientGameWorld);
		fikaClientGameWorld.AudioSourceCulling = gameObject.GetOrAddComponent<AudioSourceCulling>();
		fikaClientGameWorld.FikaClientWorld = FikaClientWorld.Create(fikaClientGameWorld);
		FikaSingleton<FikaClientGameWorld>.Create(fikaClientGameWorld);
		return fikaClientGameWorld;
	}

	public override void ShotDelegate(Shot shotResult)
	{
		if (shotResult == null || shotResult.IsFlyingOutOfTime)
		{
			return;
		}
		DamageInfo damageInfo = new DamageInfo(EDamageType.Bullet, shotResult);
		ShotId shotID = new ShotId(shotResult.Ammo.Id, shotResult.FragmentIndex);
		PlayerHitInfo playerHitInfo = ((shotResult.HittedBallisticCollider != null) ? shotResult.HittedBallisticCollider.ApplyHit(damageInfo, shotID) : null);
		shotResult.AddClientHitPosition(playerHitInfo);
		ExplosiveAmmoComponent itemComponent = shotResult.Ammo.GetItemComponent<ExplosiveAmmoComponent>();
		if (itemComponent != null && shotResult.TimeSinceShot >= itemComponent.Template.FuzeArmTimeSec)
		{
			if (Singleton<Effects>.Instantiated)
			{
				string explosionType = itemComponent.Template.ExplosionType;
				if (!string.IsNullOrEmpty(explosionType) && shotResult.IsFirstHit)
				{
					Singleton<Effects>.Instance.EmitGrenade(explosionType, shotResult.HitPoint, shotResult.HitNormal, shotResult.IsForwardHit ? 1 : 0);
				}
				if (itemComponent.Template.ShowHitEffectOnExplode)
				{
					Singleton<Effects>.Instance.EffectsCommutator.PlayHitEffect(shotResult, playerHitInfo);
				}
			}
			Grenade.Explosion(null, itemComponent, shotResult.HitPoint, shotResult.Player.iPlayer.Id, SharedBallisticsCalculator, shotResult.Weapon, shotResult.HitNormal * 0.08f);
		}
		else if (Singleton<Effects>.Instantiated)
		{
			Singleton<Effects>.Instance.EffectsCommutator.PlayHitEffect(shotResult, playerHitInfo);
		}
	}

	public override GrenadeFactory CreateGrenadeFactory()
	{
		return new FikaClientGrenadeFactory();
	}

	public override Task InitLevel(ItemFactory itemFactory, ObjectsFactoryConfig config, bool loadBundlesAndCreatePools = true, Il2CppSystem.Collections.Generic.List<ResourceKey> resources = null, Il2CppSystem.IProgress<InitLevelProgress> progress = null, CancellationToken ct = null)
	{
		return NativeTask.FromManaged(MainThreadDispatcher.RunAsync(async () =>
		{
			if (_insideBaseInitLevel)
			{
				throw new System.InvalidOperationException("InitLevel re-entered while the native base call was still in flight; the generated wrapper of this interop build dispatches virtually after all.");
			}
			_insideBaseInitLevel = true;
			try
			{
				await FikaRaidMemory.ReleaseWorldSwapAsync("new map: before the native level load");
				await TransitReloadGate.WaitForHostReloadStartAsync("the level of the joined raid");
				await NativeBaseCalls.Call72(this, itemFactory, config, loadBundlesAndCreatePools, resources, progress, ct).AsManaged();
				RaidInteractionSync.LevelReady(this);
			}
			catch (System.Exception)
			{
				throw;
			}
			finally
			{
				_insideBaseInitLevel = false;
			}
		}));
	}

	public override void SpawnLootCorpse(JsonCorpse lootItem)
	{
		if (lootItem == null)
		{
			FikaGlobals.LogWarning("SpawnLootCorpse received a null JsonCorpse descriptor", "SpawnLootCorpse");
		}
		else
		{
			NativeBaseCalls.CallClientGameWorldSpawnLootCorpse(this, lootItem);
		}
	}

	public override void PlayerTick(float dt)
	{
		for (int num = AllAlivePlayersList.Count - 1; num >= 0; num--)
		{
			Player player = AllAlivePlayersList[num];
			try
			{
				player.UpdateTick();
			}
			catch (System.Exception value)
			{
				FikaGlobals.LogError($"[{player.FullIdInfo}] tick operation exception: {value}", "PlayerTick");
			}
		}
	}

	public override void AfterPlayerTick(float dt)
	{
	}

	public override void UpdateSynchronizableObjectLogic(float dt)
	{
	}

	public override void InitAirdrop(string lootTemplateId = null, bool takeNearbyPoint = false, Vector3 position = default(Vector3))
	{
	}

	public override SynchronizableObjectLogicProcessor SyncObjectProcessorFactory()
	{
		ClientSynchronizableObjectLogicProcessor = new ClientSynchronizableObjectLogicProcessor
		{
			TripwireManager = new TripwireManager(Singleton<GameWorld>.Instance)
		};
		return ClientSynchronizableObjectLogicProcessor;
	}

	public override void Dispose()
	{
		RaidInteractionSync.Release(this);
		ReleaseSynchronizableObjects();
		NativeBaseCalls.Call6(this);
		FikaSingleton<FikaClientGameWorld>.Release(this);
		NetManagerUtils.DestroyNetManager(isServer: false);
	}

	private void ReleaseSynchronizableObjects()
	{
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		try
		{
			SynchronizableObjectLogicProcessor synchronizableObjectLogicProcessor = SynchronizableObjectLogicProcessor;
			if (synchronizableObjectLogicProcessor == null)
			{
				FikaGlobals.LogInfo("[Dispose] no synchronizable object processor; nothing to release", "ReleaseSynchronizableObjects");
				return;
			}
			System.Collections.Generic.List<SynchronizableObject> list = synchronizableObjectLogicProcessor.GetSynchronizableObjects().ToList();
			if (list.Count == 0)
			{
				FikaGlobals.LogInfo("[Dispose] releasing synchronizable objects: none in the world", "ReleaseSynchronizableObjects");
				return;
			}
			FikaGlobals.LogInfo($"[Dispose] releasing {list.Count} synchronizable object(s) " + "before the native world teardown", "ReleaseSynchronizableObjects");
			for (int i = 0; i < list.Count; i++)
			{
				SynchronizableObject synchronizableObject = list[i];
				if (synchronizableObject.Logic == null)
				{
					num3++;
					continue;
				}
				bool flag = true;
				try
				{
					flag = ((Component)(object)synchronizableObject).gameObject != null;
				}
				catch (System.Exception)
				{
					flag = false;
				}
				if (!flag)
				{
					num3++;
					continue;
				}
				try
				{
					synchronizableObject.remove_OnUpdateRequired((System.Action<SynchronizableObject>)synchronizableObjectLogicProcessor.UpdateRequiredHandler);
					synchronizableObject.Logic.ReturnToPool();
					synchronizableObject.ReturnToPool();
					num++;
				}
				catch (System.Exception ex2)
				{
					num2++;
					FikaGlobals.LogWarning("FikaClientGameWorld.Dispose: sync object " + ((Il2CppSystem.Object)(object)synchronizableObject)?.GetIl2CppType().Name + " release failed: " + ex2.Message, "ReleaseSynchronizableObjects");
				}
			}
			FikaGlobals.LogInfo($"[Dispose] synchronizable objects released={num} failed={num2} skipped={num3}", "ReleaseSynchronizableObjects");
		}
		catch (System.Exception ex3)
		{
			FikaGlobals.LogWarning("[Dispose] releasing the synchronizable objects failed: " + ex3.Message, "ReleaseSynchronizableObjects");
		}
	}

	public override void PlantTripwire(Item item, int playerRaidId, Vector3 fromPosition, Vector3 toPosition)
	{
	}

	public override void TriggerTripwire(TripwireSynchronizableObject tripwire)
	{
	}

	public override void DeActivateTripwire(TripwireSynchronizableObject tripwire)
	{
	}
}
