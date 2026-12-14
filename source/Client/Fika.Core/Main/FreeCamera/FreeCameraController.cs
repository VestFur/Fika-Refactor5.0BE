using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BSG.CameraEffects;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.Settings;
using EFT.UI;
using Fika.Core.Main.Components;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.UI;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Koenigz.PerfectCulling;
using Koenigz.PerfectCulling.EFT;
using TMPro;
using UnityEngine;

namespace Fika.Core.Main.FreeCamera;

public class FreeCameraController : MonoBehaviour
{
	private EftBattleUIScreen _playerUI;

	private GameObject _cameraParent;

	private bool _isSpectator;

	private FreeCamera _freeCamScript;

	private bool _uiHidden;

	private bool _effectsCleared;

	private GamePlayerOwner _gamePlayerOwner;

	private Vector3 _lastKnownPosition;

	private CoopHandler _coopHandler;

	private TextMeshProUGUI _extractText;

	private bool _extracted;

	private DeathFade _deathFade;

	private bool _deathFadeEnabled;

	private DisablerCullingObjectBase[] _allCullingObjects;

	private System.Collections.Generic.List<PerfectCullingBakeGroup> _previouslyActiveBakeGroups;

	private bool _hasEnabledCulling;

	private System.Action<EDamageType> _diedHandler;

	private bool _diedSubscribed;

	private bool _startDiagnosed;

	private bool _deathFadeInitialized;

	private bool _extractHooked;

	private FikaPlayer Player => Singleton<GameWorld>.Instance?.MainPlayer?.TryCast<FikaPlayer>();

	public bool IsScriptActive
	{
		get
		{
			if (_freeCamScript != null)
			{
				return _freeCamScript.IsActive;
			}
			return false;
		}
	}

	public Camera CameraMain { get; private set; }

	private EftBattleUIScreen BattleUI
	{
		get
		{
			if ((UnityEngine.Object)(object)_playerUI == null)
			{
				GameObject gameObject = GameObject.Find("BattleUIScreen");
				if (gameObject == null)
				{
					return null;
				}
				_playerUI = gameObject.GetComponent<EftBattleUIScreen>();
				if ((UnityEngine.Object)(object)_playerUI == null)
				{
					return null;
				}
			}
			return _playerUI;
		}
		set
		{
			_playerUI = value;
		}
	}

	public FreeCameraController(nint pointer)
		: base(pointer)
	{
	}

	public FreeCameraController()
		: this(ClassInjector.DerivedConstructorPointer<FreeCameraController>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	protected void Awake()
	{
		_cameraParent = new GameObject("CameraParent");
		_cameraParent.GetOrAddComponent<Camera>().enabled = false;
		_isSpectator = FikaBackendUtils.IsSpectator;
	}

	private void TrySubscribeDied()
	{
		if (_diedSubscribed)
		{
			return;
		}
		try
		{
			FikaPlayer player = Player;
			if (player == null)
			{
				return;
			}
			ActiveHealthController activeHealthController = player.ActiveHealthController;
			if (!(activeHealthController == null))
			{
				if (_diedHandler == null)
				{
					_diedHandler = MainPlayer_DiedEvent;
				}
				activeHealthController.DiedEvent += _diedHandler;
				_diedSubscribed = true;
				FikaGlobals.LogWarning("[Freecam] DiedEvent subscribed (spectate chain armed)", "TrySubscribeDied");
			}
		}
		catch (System.Exception ex)
		{
			if (!_startDiagnosed)
			{
				_startDiagnosed = true;
				FikaGlobals.LogWarning("[Freecam] could not subscribe DiedEvent: " + ex.GetType().Name + ": " + ex.Message, "TrySubscribeDied");
			}
		}
	}

	private void TryResolveCameraParts()
	{
		try
		{
			if (CameraMain == null)
			{
				ICameraManager instance = CameraManager.Instance;
				if (instance != null && instance.Camera != null)
				{
					CameraMain = instance.Camera;
				}
			}
			if (CameraMain == null)
			{
				return;
			}
			if (_freeCamScript == null)
			{
				_freeCamScript = CameraMain.gameObject.AddComponent<FreeCamera>();
			}
			if (_freeCamScript == null)
			{
				return;
			}
			if ((UnityEngine.Object)(object)_gamePlayerOwner == null)
			{
				Player localPlayerFromWorld = GetLocalPlayerFromWorld();
				if (localPlayerFromWorld != null)
				{
					_gamePlayerOwner = localPlayerFromWorld.GetComponentInChildren<GamePlayerOwner>();
				}
			}
			if (!((UnityEngine.Object)(object)_gamePlayerOwner == null))
			{
				if (_deathFade == null)
				{
					_deathFade = CameraMain.GetComponent<DeathFade>();
				}
				if (_deathFade != null && !_deathFadeInitialized)
				{
					_deathFade.DisableEffectInstant();
					_deathFade.enabled = false;
					_deathFadeInitialized = true;
				}
				if (_allCullingObjects == null)
				{
					_allCullingObjects = UnityEngine.Object.FindObjectsOfType<DisablerCullingObjectBase>();
					_previouslyActiveBakeGroups = new System.Collections.Generic.List<PerfectCullingBakeGroup>();
				}
				if (_coopHandler == null && CoopHandler.TryGetCoopHandler(out var coopHandler))
				{
					_coopHandler = coopHandler;
				}
				if (!_extractHooked)
				{
					CoopGame.MainPlayerExtracted = (System.Action<FikaPlayer>)System.Delegate.Combine(CoopGame.MainPlayerExtracted, new System.Action<FikaPlayer>(MainPlayerExtracted));
					_extractHooked = true;
				}
			}
		}
		catch (System.Exception ex)
		{
			if (!_startDiagnosed)
			{
				_startDiagnosed = true;
				FikaGlobals.LogWarning("[Freecam] camera parts not ready yet: " + ex.GetType().Name + ": " + ex.Message, "TryResolveCameraParts");
			}
		}
	}

	protected void Start()
	{
		TryResolveCameraParts();
		TrySubscribeDied();
	}

	private void MainPlayerExtracted(FikaPlayer player)
	{
		if (_extracted)
		{
			return;
		}
		if (_coopHandler.LocalGameInstance.ExtractedPlayers.Contains(Player.NetId))
		{
			Player.ActiveHealthController.DiedEvent -= _diedHandler;
			_extracted = true;
			_freeCamScript.Extracted = true;
			ShowExtractMessage();
		}
		if (!_freeCamScript.IsActive)
		{
			_freeCamScript.RecalculateOnExtract();
			ToggleUI();
			if (FikaPlugin.Instance.Settings.AllowSpectateFreeCam || _isSpectator)
			{
				_freeCamScript.transform.position = _lastKnownPosition;
				ToggleCamera();
			}
			else
			{
				ToggleSpectateCamera();
			}
		}
		if (!_effectsCleared)
		{
			if (Player != null)
			{
				Player.Muffled = false;
				Player.HeavyBreath = false;
			}
			if (CameraManager.Exist)
			{
				ClearEffects();
			}
			_effectsCleared = true;
		}
	}

	private void MainPlayer_DiedEvent(EDamageType obj)
	{
		FikaGlobals.LogWarning($"[Freecam] DiedEvent fired: damageType={obj}, deathFade={_deathFade != null}, deathFadeEnabled={_deathFadeEnabled}, spectator={_isSpectator}", "MainPlayer_DiedEvent");
		try
		{
			Player.ActiveHealthController.DiedEvent -= _diedHandler;
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[Freecam] unsubscribe failed: " + ex.GetType().Name + ": " + ex.Message, "MainPlayer_DiedEvent");
		}
		if (!_deathFadeEnabled && _deathFade != null)
		{
			_deathFade.EnableEffect();
			_deathFadeEnabled = true;
		}
		this.StartCoroutine(DeathRoutine(), "MainPlayer_DiedEvent");
	}

	protected void Update()
	{
		//IL_017c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0181: Unknown result type (might be due to invalid IL or missing references)
		TryResolveCameraParts();
		TrySubscribeDied();
		if (!_startDiagnosed)
		{
			_startDiagnosed = true;
			FikaGlobals.LogWarning($"[Freecam] first Update: camera={CameraMain != null}, freecam={_freeCamScript != null}, owner={(UnityEngine.Object)(object)_gamePlayerOwner != null}, player={Player != null}, subscribed={_diedSubscribed}", "Update");
		}
		if ((UnityEngine.Object)(object)_gamePlayerOwner == null || Player == null || Player.ActiveHealthController == null)
		{
			return;
		}
		CoopHandler.EQuitState quitState = _coopHandler.QuitState;
		if (quitState != CoopHandler.EQuitState.Extracted)
		{
			_lastKnownPosition = Player.PlayerBones.Neck.position;
		}
		if (_extracted && !_freeCamScript.IsActive)
		{
			ToggleUI();
			if (FikaPlugin.Instance.Settings.AllowSpectateFreeCam || _isSpectator)
			{
				ToggleCamera();
			}
			else
			{
				ToggleSpectateCamera();
			}
		}
		KeyboardShortcut value = FikaPlugin.Instance.Settings.FreeCamButton.Value;
		if (value.IsDown())
		{
			if (!FikaPlugin.Instance.Settings.AllowFreeCam)
			{
				return;
			}
			if (quitState == CoopHandler.EQuitState.None)
			{
				ToggleCamera();
				ToggleUI();
				return;
			}
		}
		if (quitState == CoopHandler.EQuitState.Extracted)
		{
			_ = _extracted;
		}
	}

	private IEnumerator DeathRoutine()
	{
		FikaGlobals.LogWarning($"[Freecam] DeathRoutine started: spectator={_isSpectator}", "DeathRoutine");
		if (!_isSpectator)
		{
			yield return new WaitSeconds(5f);
			FikaGlobals.LogWarning("[Freecam] DeathRoutine: 5s wait finished", "DeathRoutine");
		}
		if (_deathFade == null)
		{
			ICameraManager instance = CameraManager.Instance;
			if (instance != null && instance.Camera != null)
			{
				_deathFade = instance.Camera.GetComponent<DeathFade>();
			}
		}
		if (_deathFade != null)
		{
			_deathFade.DisableEffect();
			_deathFadeEnabled = false;
			FikaGlobals.LogWarning("[Freecam] DeathRoutine: death fade disabled", "DeathRoutine");
		}
		else
		{
			FikaGlobals.LogWarning("[Freecam] DeathRoutine: no DeathFade component to disable", "DeathRoutine");
		}
		ICameraManager instance2 = CameraManager.Instance;
		if (instance2 == null || instance2.EffectsController == null)
		{
			yield break;
		}
		if (instance2.Camera != null)
		{
			instance2.Camera.fieldOfView = (int)Singleton<SettingsManager>.Instance.Game.Settings.FieldOfView;
		}
		if (_deathFade != null)
		{
			_deathFade.DisableEffect();
		}
		if (!_freeCamScript.IsActive)
		{
			FikaGlobals.LogWarning($"[Freecam] DeathRoutine: switching camera (allowSpectateFreeCam={FikaPlugin.Instance.Settings.AllowSpectateFreeCam}, spectator={_isSpectator})", "DeathRoutine");
			ToggleUI();
			if (FikaPlugin.Instance.Settings.AllowSpectateFreeCam || _isSpectator)
			{
				ToggleCamera();
				if (_isSpectator)
				{
					_freeCamScript.CycleSpectatePlayers();
				}
			}
			else
			{
				ToggleSpectateCamera();
			}
		}
		ShowExtractMessage();
		if (!_effectsCleared)
		{
			if (Player != null)
			{
				Player.Muffled = false;
				Player.HeavyBreath = false;
			}
			if (CameraManager.Exist)
			{
				ClearEffects();
			}
			_effectsCleared = true;
		}
	}

	private void ClearEffects()
	{
		ICameraManager instance = CameraManager.Instance;
		EffectsController effectsController = ((Il2CppObjectBase)instance.EffectsController)?.TryCast<EffectsController>();
		effectsController?.OnGlassesChanged(null, isActive: false);
		BloodOnScreen bloodOnScreen = effectsController?._bloodOnScreen;
		if (bloodOnScreen != null)
		{
			UnityEngine.Object.Destroy(bloodOnScreen);
		}
		Il2CppSystem.Collections.Generic.List<EffectsController.EffectAccumulator> list = effectsController?._effectAccumulators;
		if (list != null)
		{
			for (int i = 0; i < list.Count; i++)
			{
				EffectsController.EffectAccumulator effectAccumulator = list[i];
				while (effectAccumulator.ActiveEffects.Count > 0)
				{
					IHealthEffect effect = effectAccumulator.ActiveEffects[0];
					effectAccumulator.DeleteEffect(effect);
				}
			}
			list.Clear();
		}
		CC_Wiggle component = instance.Camera.gameObject.GetComponent<CC_Wiggle>();
		if (component != null)
		{
			component.enabled = false;
		}
		Il2CppArrayBase<CC_Blend> components = instance.Camera.gameObject.GetComponents<CC_Blend>();
		if (components.Length > 0)
		{
			foreach (CC_Blend item in components)
			{
				item.enabled = false;
			}
		}
		if (effectsController != null)
		{
			UnityEngine.Object.Destroy(effectsController);
		}
		VisorEffect visorEffect = ((Il2CppObjectBase)(effectsController?.VisorEffect))?.TryCast<VisorEffect>();
		if (visorEffect != null)
		{
			visorEffect.Clear();
			UnityEngine.Object.Destroy(visorEffect);
		}
		HysteresisFilter hysteresisFilter = ((Il2CppObjectBase)(effectsController?.VisorSwitcher))?.TryCast<HysteresisFilter>();
		if (hysteresisFilter != null)
		{
			hysteresisFilter.Deinit();
			UnityEngine.Object.Destroy(hysteresisFilter);
		}
		NightVision nightVision = ((Il2CppObjectBase)(effectsController?.NightVision))?.TryCast<NightVision>();
		if (nightVision != null && nightVision.On)
		{
			nightVision.Switch(on: false);
		}
		ThermalVision thermalVision = effectsController?._thermalVision;
		if (thermalVision != null && thermalVision.On)
		{
			thermalVision.Switch(on: false);
		}
	}

	private void ShowExtractMessage()
	{
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_007b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		if (FikaPlugin.Instance.Settings.ShowExtractMessage.Value)
		{
			KeyboardShortcut value = FikaPlugin.Instance.Settings.ExtractKey.Value;
			string text = value.MainKey.ToString();
			value = FikaPlugin.Instance.Settings.ExtractKey.Value;
			if (value.Modifiers.Any())
			{
				value = FikaPlugin.Instance.Settings.ExtractKey.Value;
				text = string.Join(" + ", value.Modifiers) + " + " + text;
			}
			_extractText = FikaUIGlobals.CreateOverlayText(string.Format("F_UI_ExtractMessage".Localized(), "'" + text + "'"));
		}
	}

	public void ToggleCamera()
	{
		if (!(Player == null))
		{
			if (!_freeCamScript.IsActive)
			{
				SetPlayerToFreecamMode(Player);
			}
			else
			{
				SetPlayerToFirstPersonMode(Player);
			}
		}
	}

	public void ForceFirstPersonView()
	{
		if (Player == null)
		{
			return;
		}
		if (_freeCamScript != null && _freeCamScript.IsActive)
		{
			SetPlayerToFirstPersonMode(Player);
			return;
		}
		if ((UnityEngine.Object)(object)_gamePlayerOwner != null)
		{
			((Behaviour)(object)_gamePlayerOwner).enabled = true;
		}
		if (_freeCamScript != null)
		{
			_freeCamScript.IsActive = false;
			_freeCamScript.transform.SetParent(null);
		}
		SetExternalCameraControl(Player, external: false);
		Player.PointOfView = EPointOfView.FirstPerson;
		if (Player.PlayerBody != null)
		{
			Player.PlayerBody.PointOfView.Value = EPointOfView.FirstPerson;
		}
		Player.GetComponent<PlayerCameraController>()?.UpdatePointOfView();
	}

	public void ToggleSpectateCamera()
	{
		if (Player == null || _freeCamScript.IsActive)
		{
			return;
		}
		System.Collections.Generic.List<FikaPlayer> list = _freeCamScript.RecalculateAndGetPlayers();
		if (list.Count == 0)
		{
			_freeCamScript.transform.position = _lastKnownPosition;
			ToggleCamera();
			return;
		}
		FikaPlayer currentPlayer = list[0];
		_freeCamScript.SetCurrentPlayer(currentPlayer);
		Player.PointOfView = EPointOfView.ThirdPerson;
		if (Player.PlayerBody != null)
		{
			Player.PlayerBody.PointOfView.Value = EPointOfView.FreeCamera;
			Player.GetComponent<PlayerCameraController>().UpdatePointOfView();
		}
		SetExternalCameraControl(Player, external: true);
		((Behaviour)(object)_gamePlayerOwner).enabled = false;
		_freeCamScript.SetActive(active: true, _extracted);
		_freeCamScript.Attach3rdPerson();
	}

	private void ToggleUI()
	{
		if (!(Player == null) && !((UnityEngine.Object)(object)BattleUI == null) && !(((Component)(object)BattleUI).gameObject == null))
		{
			((Component)(object)BattleUI).gameObject.SetActive(_uiHidden);
			_uiHidden = !_uiHidden;
		}
	}

	private void SetPlayerToFreecamMode(Player localPlayer)
	{
		localPlayer.PointOfView = EPointOfView.ThirdPerson;
		if (localPlayer.PlayerBody != null)
		{
			localPlayer.PlayerBody.PointOfView.Value = EPointOfView.FreeCamera;
			localPlayer.GetComponent<PlayerCameraController>().UpdatePointOfView();
		}
		SetExternalCameraControl(localPlayer, external: true);
		((Behaviour)(object)_gamePlayerOwner).enabled = false;
		_freeCamScript.SetActive(active: true, _extracted);
	}

	private static void SetExternalCameraControl(Player localPlayer, bool external)
	{
		PlayerCameraController component = localPlayer.GetComponent<PlayerCameraController>();
		if (component != null)
		{
			component.ExternalControl = external;
		}
	}

	private void SetPlayerToFirstPersonMode(Player localPlayer)
	{
		((Behaviour)(object)_gamePlayerOwner).enabled = true;
		_freeCamScript.SetActive(active: false, _extracted);
		SetExternalCameraControl(localPlayer, external: false);
		localPlayer.PointOfView = EPointOfView.FirstPerson;
		CameraManager.Instance.SetOcclusionCullingEnabled(new Il2CppSystem.Nullable<bool>(value: true));
		if (_hasEnabledCulling)
		{
			EnableAllCullingObjects();
		}
	}

	public void DisableAllCullingObjects()
	{
		int num = 0;
		DisablerCullingObjectBase[] allCullingObjects = _allCullingObjects;
		foreach (DisablerCullingObjectBase disablerCullingObjectBase in allCullingObjects)
		{
			if (!disablerCullingObjectBase.HasEntered)
			{
				num++;
				disablerCullingObjectBase.SetComponentsEnabled(hasEntered: true);
			}
		}
		PerfectCullingAdaptiveGrid perfectCullingAdaptiveGrid = UnityEngine.Object.FindObjectOfType<PerfectCullingAdaptiveGrid>();
		if (perfectCullingAdaptiveGrid != null && perfectCullingAdaptiveGrid.RuntimeGroupMapping.Count > 0)
		{
			foreach (PerfectCullingCrossSceneGroup item in perfectCullingAdaptiveGrid.RuntimeGroupMapping)
			{
				foreach (PerfectCullingBakeGroup bakeGroup in item.bakeGroups)
				{
					if (!bakeGroup.IsEnabled)
					{
						bakeGroup.IsEnabled = true;
					}
					else
					{
						_previouslyActiveBakeGroups.Add(bakeGroup);
					}
				}
				item.enabled = false;
			}
		}
		_hasEnabledCulling = true;
	}

	public void EnableAllCullingObjects()
	{
		int num = 0;
		DisablerCullingObjectBase[] allCullingObjects = _allCullingObjects;
		foreach (DisablerCullingObjectBase disablerCullingObjectBase in allCullingObjects)
		{
			if (!disablerCullingObjectBase.HasEntered)
			{
				num++;
				disablerCullingObjectBase.SetComponentsEnabled(hasEntered: false);
			}
		}
		PerfectCullingAdaptiveGrid perfectCullingAdaptiveGrid = UnityEngine.Object.FindObjectOfType<PerfectCullingAdaptiveGrid>();
		if (perfectCullingAdaptiveGrid != null && perfectCullingAdaptiveGrid.RuntimeGroupMapping.Count > 0)
		{
			foreach (PerfectCullingCrossSceneGroup item in perfectCullingAdaptiveGrid.RuntimeGroupMapping)
			{
				item.enabled = true;
				foreach (PerfectCullingBakeGroup bakeGroup in item.bakeGroups)
				{
					if (bakeGroup.IsEnabled && !_previouslyActiveBakeGroups.Contains(bakeGroup))
					{
						bakeGroup.IsEnabled = false;
					}
					else
					{
						_previouslyActiveBakeGroups.Remove(bakeGroup);
					}
				}
				_previouslyActiveBakeGroups.Clear();
			}
		}
		_hasEnabledCulling = false;
	}

	private Player GetLocalPlayerFromWorld()
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null || instance.MainPlayer == null)
		{
			return null;
		}
		return instance.MainPlayer;
	}

	public void OnDestroy()
	{
		CoopGame.MainPlayerExtracted = (System.Action<FikaPlayer>)System.Delegate.Remove(CoopGame.MainPlayerExtracted, new System.Action<FikaPlayer>(MainPlayerExtracted));
		if (!FikaSingleton<FreeCameraController>.TryRelease(this))
		{
			FikaGlobals.LogWarning("Unable to release FreeCameraController singleton", "OnDestroy");
		}
		UnityEngine.Object.Destroy(_cameraParent);
		UnityEngine.Object.Destroy(_freeCamScript);
		if (_extractText != null)
		{
			UnityEngine.Object.Destroy(_extractText);
		}
		UnityEngine.Object.Destroy(this);
	}
}
