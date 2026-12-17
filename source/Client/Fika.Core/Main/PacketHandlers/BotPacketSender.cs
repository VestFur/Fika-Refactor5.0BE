using System.Threading.Tasks;
using EFT;
using Fika.Core.Main.Players;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Player;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace Fika.Core.Main.PacketHandlers;

public sealed class BotPacketSender : MonoBehaviour, IPacketSender
{
	private FikaPlayer _player;

	private bool _sendPackets;

	private int _animHash;

	public bool SendState { get; set; }

	public IFikaNetworkManager NetworkManager { get; set; }

	private bool IsMoving => _player.MovementContext.PlayerAnimator.Animator.GetBool(_animHash);

	public BotPacketSender(nint pointer)
		: base(pointer)
	{
	}

	public BotPacketSender()
		: this(ClassInjector.DerivedConstructorPointer<BotPacketSender>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public static Task<BotPacketSender> Create(FikaBot bot)
	{
		BotPacketSender botPacketSender = bot.gameObject.AddComponent<BotPacketSender>();
		botPacketSender._player = bot;
		botPacketSender.NetworkManager = FikaSingleton<FikaServer>.Instance;
		botPacketSender._animHash = PlayerAnimator.INERT_PARAM_HASH;
		botPacketSender.SendState = true;
		return Task.FromResult(botPacketSender);
	}

	public void Init()
	{
	}

	public void OnEnable()
	{
		_sendPackets = true;
	}

	public void OnDisable()
	{
		_sendPackets = false;
	}

	public void SendPlayerState()
	{
		if (_sendPackets)
		{
			PlayerStateData packet = new PlayerStateData(_player, IsMoving);
			NetworkManager.SendPlayerState(ref packet);
		}
	}

	public bool WriteState(NetDataWriter writer)
	{
		if (!_sendPackets)
		{
			return false;
		}
		PlayerStateData value = new PlayerStateData(_player, IsMoving);
		writer.PutUnmanaged(value);
		return true;
	}

	public void DestroyThis()
	{
		NetworkManager = null;
		Object.Destroy(this);
	}
}
