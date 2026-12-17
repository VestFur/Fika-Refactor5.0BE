using System;
using EFT;
using EFT.Communications;
using Fika.Core.Main.Components;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;
using Fika.Core.UI;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class ClientExtract : IPoolSubPacket, IDisposable
{
	public int NetId;

	private ClientExtract()
	{
	}

	public static ClientExtract CreateInstance()
	{
		return new ClientExtract();
	}

	public static ClientExtract FromValue(int netId)
	{
		ClientExtract packet = GenericSubPacketPoolManager.Instance.GetPacket<ClientExtract>(EGenericSubPacketType.ClientExtract);
		packet.NetId = netId;
		return packet;
	}

	public void Execute(FikaPlayer player = null)
	{
		CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler;
		if (FikaBackendUtils.IsServer)
		{
			FikaFinalMissionDirector.PlayerExtracted(NetId);
		}
		if (coopHandler == null)
		{
			FikaGlobals.LogWarning("ClientExtract: CoopHandler was null! This is probably harmless.", "Execute");
		}
		else
		{
			if (!coopHandler.Players.TryGetValue(NetId, out var value))
			{
				return;
			}
			if (FikaBackendUtils.IsServer)
			{
				RaidInteractionSync.OnDisconnected(value);
			}
			coopHandler.Players.Remove(NetId);
			coopHandler.HumanPlayers.Remove(value);
			if (!coopHandler.ExtractedPlayers.Contains(NetId))
			{
				coopHandler.ExtractedPlayers.Add(NetId);
				IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
				if (instance != null)
				{
					instance.ExtractedPlayers.Add(NetId);
					if (FikaBackendUtils.IsServer && instance.GameController is HostGameController hostGameController)
					{
						hostGameController.ClearHostAI(value);
					}
					if (FikaPlugin.Instance.Settings.ShowNotifications.Value)
					{
						string text = ((!string.IsNullOrEmpty(value.Profile.Info.MainProfileNickname)) ? value.Profile.Info.MainProfileNickname : value.Profile.Nickname);
						FikaNotifications.DisplayMessageNotification(string.Format("F_Client_GroupMemberExtracted".Localized(), FikaUIGlobals.ColorizeText(FikaUIGlobals.EColor.GREEN, text)), ENotificationDurationType.Default, ENotificationIconType.EntryPoint);
					}
				}
			}
			if (value != null)
			{
				value.Dispose();
				FikaPoolRelease.ReturnToPool(value.gameObject, "client-extract");
			}
		}
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(NetId);
	}

	public void Deserialize(NetDataReader reader)
	{
		NetId = reader.GetInt();
	}

	public void Dispose()
	{
		NetId = 0;
	}
}
