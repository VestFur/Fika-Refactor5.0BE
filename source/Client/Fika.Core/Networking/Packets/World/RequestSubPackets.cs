using System.Collections.Generic;
using System.Linq;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.Weather;
using Fika.Core.Main.Components;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using UnityEngine;

namespace Fika.Core.Networking.Packets.World;

public static class RequestSubPackets
{
	public class SpawnPointRequest : IRequestPacket
	{
		public string Infiltration;

		public Vector3 Position;

		public Quaternion Rotation;

		public SpawnPointRequest(string name, Vector3 position, Quaternion rotation)
		{
			Infiltration = name;
			Position = position;
			Rotation = rotation;
		}

		public SpawnPointRequest()
		{
		}

		public SpawnPointRequest(NetDataReader reader)
		{
			Infiltration = reader.GetString();
			Position = reader.GetUnmanaged<Vector3>();
			Rotation = reader.GetUnmanaged<Quaternion>();
		}

		public void HandleRequest(NetPeer peer, FikaServer server)
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null && FikaBackendUtils.IsServer && !string.IsNullOrEmpty(instance.GameController.InfiltrationPoint) && instance.GameController.SpawnPoint != null)
			{
				RequestPacket packet = new RequestPacket
				{
					Type = ERequestSubPacketType.SpawnPoint,
					RequestSubPacket = new SpawnPointRequest(instance.GameController.InfiltrationPoint, instance.GameController.SpawnPoint.Position, instance.GameController.SpawnPoint.Rotation)
				};
				server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
			}
			else
			{
				FikaGlobals.LogError("SpawnPointRequest::HandleRequest: CoopGame was null upon receiving packet!", "HandleRequest");
			}
		}

		public void HandleResponse()
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null)
			{
				if (!string.IsNullOrEmpty(Infiltration))
				{
					instance.GameController.InfiltrationPoint = Infiltration;
					instance.GameController.ClientSpawnPosition = Position;
					instance.GameController.ClientSpawnRotation = Rotation;
					FikaGlobals.LogInfo($"Received spawn position from host: {Position:F2}, rotation: {Rotation:F2}", "HandleResponse");
				}
				else
				{
					FikaGlobals.LogError("SpawnPointRequest::HandleResponse: Infiltration was empty!", "HandleResponse");
				}
			}
			else
			{
				FikaGlobals.LogError("SpawnPointRequest::HandleResponse: CoopGame was null upon receiving packet!", "HandleResponse");
			}
		}

		public void Serialize(NetDataWriter writer)
		{
			writer.Put(Infiltration);
			writer.PutUnmanaged(Position);
			writer.PutUnmanaged(Rotation);
		}
	}

	public class WeatherRequest : IRequestPacket
	{
		public ESeason Season;

		public Vector3 SpringSnowFactor;

		public WeatherNode[] WeatherClasses;

		public WeatherRequest()
		{
		}

		public WeatherRequest(NetDataReader reader)
		{
			Season = reader.GetEnum<ESeason>();
			SpringSnowFactor = reader.GetUnmanaged<Vector3>();
			int num = reader.GetInt();
			WeatherClasses = new WeatherNode[num];
			for (int i = 0; i < num; i++)
			{
				WeatherClasses[i] = reader.GetWeatherClass();
			}
		}

		public void HandleRequest(NetPeer peer, FikaServer server)
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null && instance.GameController.WeatherClasses != null && instance.GameController.WeatherClasses.Length != 0)
			{
				RequestPacket packet = new RequestPacket
				{
					Type = ERequestSubPacketType.Weather,
					RequestSubPacket = new WeatherRequest
					{
						Season = instance.Season,
						SpringSnowFactor = ((instance.SeasonsSettings != null) ? instance.SeasonsSettings.SpringSnowFactor : Vector3.zero),
						WeatherClasses = instance.GameController.WeatherClasses
					}
				};
				server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
			}
		}

		public void HandleResponse()
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null)
			{
				instance.Season = Season;
				if (SpringSnowFactor != Vector3.zero)
				{
					instance.SeasonsSettings = new SeasonsSettings
					{
						SpringSnowFactor = SpringSnowFactor
					};
				}
				instance.GameController.WeatherClasses = WeatherClasses;
			}
			else
			{
				FikaGlobals.LogError("WeatherRequest::HandleResponse: CoopGame was null upon receiving packet!", "HandleResponse");
			}
		}

		public void Serialize(NetDataWriter writer)
		{
			writer.PutEnum(Season);
			writer.PutUnmanaged(SpringSnowFactor);
			int num = WeatherClasses.Length;
			writer.Put(num);
			for (int i = 0; i < num; i++)
			{
				writer.PutWeatherClass(WeatherClasses[i]);
			}
		}
	}

	public class ExfiltrationRequest : IRequestPacket
	{
		public byte[] Data;

		private const int SnapshotMagic = 1179340853;

		public ExfiltrationRequest()
		{
		}

		public ExfiltrationRequest(NetDataReader reader)
		{
			Data = reader.GetByteArray();
		}

		public void HandleRequest(NetPeer peer, FikaServer server)
		{
			if (ExfiltrationController.Instance == null)
			{
				FikaGlobals.LogError("ExfiltrationRequest::HandleRequest: ExfiltrationController was null!", "HandleRequest");
				return;
			}
			ExfiltrationController instance = ExfiltrationController.Instance;
			FikaGlobals.LogInfo($"ExfiltrationRequest: serving {instance.ExfiltrationPoints?.Length ?? 0} exits and {instance.SecretExfiltrationPoints?.Length ?? 0} secret exits to peer {peer.Id}", "HandleRequest");
			RequestPacket packet = new RequestPacket
			{
				Type = ERequestSubPacketType.Exfiltration,
				RequestSubPacket = new ExfiltrationRequest
				{
					Data = CaptureSnapshot(instance.ExfiltrationPoints, instance.SecretExfiltrationPoints)
				}
			};
			server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}

		public void HandleResponse()
		{
			if (Data == null || Data.Length == 0)
			{
				FikaGlobals.LogError("ExfiltrationRequest::HandleRequest: Data was null or empty!", "HandleResponse");
				return;
			}
			if (ExfiltrationController.Instance == null)
			{
				FikaGlobals.LogError("ExfiltrationRequest::HandleRequest: ExfiltrationController was null!", "HandleResponse");
				return;
			}
			int value = ApplySnapshot(Data, ExfiltrationController.Instance.ExfiltrationPoints, ExfiltrationController.Instance.SecretExfiltrationPoints);
			FikaGlobals.LogInfo($"Received {value} exfils from the server", "HandleResponse");
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null && instance.GameController is ClientGameController clientGameController)
			{
				clientGameController.ExfiltrationReceived = true;
			}
		}

		internal static byte[] CaptureSnapshot(ExfiltrationPoint[] points)
		{
			NetDataWriter netDataWriter = new NetDataWriter();
			netDataWriter.Put(points.Length);
			WriteRegularPoints(netDataWriter, points);
			return netDataWriter.CopyData();
		}

		internal static byte[] CaptureSnapshot(ExfiltrationPoint[] points, SecretExfiltrationPoint[] secretPoints)
		{
			NetDataWriter netDataWriter = new NetDataWriter();
			netDataWriter.Put(1179340853);
			netDataWriter.Put(points?.Length ?? 0);
			WriteRegularPoints(netDataWriter, points);
			netDataWriter.Put(secretPoints?.Length ?? 0);
			if (secretPoints != null)
			{
				foreach (SecretExfiltrationPoint secretExfiltrationPoint in secretPoints)
				{
					netDataWriter.Put(secretExfiltrationPoint.Settings.Name);
					netDataWriter.PutEnum(secretExfiltrationPoint.Status);
					netDataWriter.Put(secretExfiltrationPoint.Settings.StartTime);
					if (secretExfiltrationPoint.Status == EExfiltrationStatus.Countdown)
					{
						netDataWriter.Put(secretExfiltrationPoint.ExfiltrationStartTime);
					}
					netDataWriter.Put(secretExfiltrationPoint.EligibleForPmc);
					netDataWriter.Put(secretExfiltrationPoint.EligibleForScav);
					netDataWriter.Put(secretExfiltrationPoint.ItemTransferred);
					netDataWriter.Put(secretExfiltrationPoint.Status != EExfiltrationStatus.Hidden);
				}
			}
			return netDataWriter.CopyData();
		}

		private static void WriteRegularPoints(NetDataWriter writer, ExfiltrationPoint[] points)
		{
			if (points == null)
			{
				return;
			}
			foreach (ExfiltrationPoint exfiltrationPoint in points)
			{
				writer.Put(exfiltrationPoint.Settings.Name);
				writer.PutEnum(exfiltrationPoint.Status);
				writer.Put(exfiltrationPoint.Settings.StartTime);
				if (exfiltrationPoint.Status == EExfiltrationStatus.Countdown)
				{
					writer.Put(exfiltrationPoint.ExfiltrationStartTime);
				}
			}
		}

		internal static int ApplySnapshot(byte[] data, ExfiltrationPoint[] points)
		{
			return ApplySnapshot(data, points, null);
		}

		internal static int ApplySnapshot(byte[] data, ExfiltrationPoint[] points, SecretExfiltrationPoint[] secretPoints)
		{
			NetDataReader netDataReader = new NetDataReader(data);
			int num = netDataReader.GetInt();
			bool flag = num == 1179340853;
			int amount = (flag ? netDataReader.GetInt() : num);
			int num2 = ApplyRegularSnapshot(netDataReader, amount, points);
			if (flag)
			{
				int num3 = netDataReader.GetInt();
				for (int i = 0; i < num3; i++)
				{
					string name = netDataReader.GetString();
					EExfiltrationStatus eExfiltrationStatus = netDataReader.GetEnum<EExfiltrationStatus>();
					int startTime = netDataReader.GetInt();
					float exfiltrationStartTime = ((eExfiltrationStatus == EExfiltrationStatus.Countdown) ? netDataReader.GetFloat() : (-1f));
					bool eligibleForPmc = netDataReader.GetBool();
					bool eligibleForScav = netDataReader.GetBool();
					bool itemTransferred = netDataReader.GetBool();
					bool flag2 = netDataReader.GetBool();
					SecretExfiltrationPoint secretExfiltrationPoint = secretPoints?.FirstOrDefault((SecretExfiltrationPoint x) => x.Settings.Name == name);
					if (secretExfiltrationPoint != null && !FikaFlareExfil.ShouldSkipPointStatus(name))
					{
						secretExfiltrationPoint.Settings.StartTime = startTime;
						if (eExfiltrationStatus == EExfiltrationStatus.Countdown)
						{
							secretExfiltrationPoint.ExfiltrationStartTime = exfiltrationStartTime;
						}
						secretExfiltrationPoint.EligibleForPmc = eligibleForPmc;
						secretExfiltrationPoint.EligibleForScav = eligibleForScav;
						secretExfiltrationPoint.ItemTransferred = itemTransferred;
						if (flag2 && secretExfiltrationPoint.Status == EExfiltrationStatus.Hidden)
						{
							secretExfiltrationPoint.ExternalDiscoverOfPoint(discoverFromTeam: false);
						}
						secretExfiltrationPoint.Status = eExfiltrationStatus;
					}
				}
				num2 += num3;
			}
			return num2;
		}

		private static int ApplyRegularSnapshot(NetDataReader reader, int amount, ExfiltrationPoint[] points)
		{
			for (int i = 0; i < amount; i++)
			{
				string name = reader.GetString();
				EExfiltrationStatus eExfiltrationStatus = reader.GetEnum<EExfiltrationStatus>();
				int startTime = reader.GetInt();
				float exfiltrationStartTime = ((eExfiltrationStatus == EExfiltrationStatus.Countdown) ? reader.GetFloat() : (-1f));
				ExfiltrationPoint exfiltrationPoint = points?.FirstOrDefault((ExfiltrationPoint x) => x.Settings.Name == name);
				if (exfiltrationPoint != null && !FikaFlareExfil.ShouldSkipPointStatus(name))
				{
					exfiltrationPoint.Settings.StartTime = startTime;
					if (eExfiltrationStatus == EExfiltrationStatus.Countdown)
					{
						exfiltrationPoint.ExfiltrationStartTime = exfiltrationStartTime;
					}
					exfiltrationPoint.Status = eExfiltrationStatus;
				}
			}
			return amount;
		}

		public void Serialize(NetDataWriter writer)
		{
			writer.PutByteArray(Data);
		}
	}

	public class TraderServicesRequest : IRequestPacket
	{
		public int NetId;

		public string TraderId;

		public List<TraderServiceAvailabilityData> Services;

		public TraderServicesRequest()
		{
		}

		public TraderServicesRequest(NetDataReader reader)
		{
			NetId = reader.GetInt();
			if (reader.GetBool())
			{
				TraderId = reader.GetString();
				return;
			}
			Services = new List<TraderServiceAvailabilityData>();
			int num = reader.GetInt();
			if (num > 0)
			{
				for (int i = 0; i < num; i++)
				{
					Services.Add(reader.GetTraderService());
				}
			}
		}

		public void HandleRequest(NetPeer peer, FikaServer server)
		{
			if (!(peer.Player == null) && NetId == peer.Player.NetId && !string.IsNullOrEmpty(TraderId) && FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.Players.TryGetValue(NetId, out var value))
			{
				List<TraderServiceAvailabilityData> services = value.GetAvailableTraderServices(TraderId).AsManaged().ToList();
				RequestPacket packet = new RequestPacket
				{
					Type = ERequestSubPacketType.TraderServices,
					RequestSubPacket = new TraderServicesRequest
					{
						NetId = NetId,
						Services = services
					}
				};
				server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
			}
		}

		public void HandleResponse()
		{
			FikaPlayer value;
			if (Services == null || Services.Count < 1)
			{
				FikaGlobals.LogWarning("OnTraderServicesPacketReceived: Services was 0, but might be intentional. Skipping...", "HandleResponse");
			}
			else if (FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.Players.TryGetValue(NetId, out value))
			{
				value.UpdateTraderServiceData(Services.ToNativeList());
			}
		}

		public void Serialize(NetDataWriter writer)
		{
			writer.Put(NetId);
			bool flag = !string.IsNullOrEmpty(TraderId);
			writer.Put(flag);
			if (flag)
			{
				writer.Put(TraderId);
				return;
			}
			int count = Services.Count;
			writer.Put(count);
			if (count > 0)
			{
				for (int i = 0; i < Services.Count; i++)
				{
					writer.PutTraderService(Services[i]);
				}
			}
		}
	}

	public class RequestCharactersPacket : IRequestPacket
	{
		public List<int> MissingIds;

		public RequestCharactersPacket(List<int> missingIds)
		{
			MissingIds = missingIds.ToList();
		}

		public RequestCharactersPacket(NetDataReader reader)
		{
			int uShort = reader.GetUShort();
			if (uShort > 0)
			{
				MissingIds = new List<int>(uShort);
				for (int i = 0; i < uShort; i++)
				{
					MissingIds.Add(reader.GetInt());
				}
			}
		}

		public void HandleRequest(NetPeer peer, FikaServer server)
		{
			int value = MissingIds?.Count ?? 0;
			int num = 0;
			int rawCount = 0;
			List<int> answeredIds = new List<int>();
			List<int> notFoundIds = new List<int>();
			if (MissingIds != null && server.CoopHandler != null)
			{
				foreach (int missingId in MissingIds)
				{
					if (!server.CoopHandler.Players.TryGetValue(missingId, out var value2))
					{
						notFoundIds.Add(missingId);
						continue;
					}
					num++;
					answeredIds.Add(missingId);
					SendCharacterPacket sendCharacterPacket = SendCharacterPacket.FromValue(new PlayerInfoPacket
					{
						Profile = value2.Profile,
						ControllerId = value2.InventoryController.CurrentId,
						FirstOperationId = value2.InventoryController.NextOperationId
					}, value2.HealthController.IsAlive, value2.IsAI, value2.Transform.position, value2.NetId, value2.CaptureRevivalState());
					bool flag = false;
					if (!value2.IsYourPlayer)
					{
						FikaPlugin instance = FikaPlugin.Instance;
						if ((instance == null || instance.Settings?.RelayOriginalCharacterBytes?.Value != false) && FikaSingleton<FikaServer>.Instantiated && FikaSingleton<FikaServer>.Instance.TryGetRawCharacterPayload(value2.NetId, out var raw) && raw != null)
						{
							sendCharacterPacket.PlayerInfoPacket.RawProfile = raw;
							flag = true;
							rawCount++;
						}
					}
#if DEBUG
					FikaGlobals.LogInfo($"[CharRelay] host answered a character request from peer {peer.Id}: netId={value2.NetId} profile={value2.Profile?.ProfileId} isAI={value2.IsAI} raw={(flag ? "original-bytes" : "reserialized")}", "HandleRequest");
#endif
					if (value2.ActiveHealthController != null)
					{
						sendCharacterPacket.PlayerInfoPacket.HealthByteArray = value2.ActiveHealthController.SerializeState();
					}
					else
					{
						ObservedPlayer observedPlayer = value2.TryCast<ObservedPlayer>();
						if ((object)observedPlayer != null)
						{
							sendCharacterPacket.PlayerInfoPacket.HealthByteArray = observedPlayer.NetworkHealthController.Store().SerializeHealthInfo();
						}
						else
						{
							sendCharacterPacket.PlayerInfoPacket.HealthByteArray = value2.Profile.Health.SerializeHealthInfo();
						}
					}
					if (value2.HandsController != null)
					{
						sendCharacterPacket.PlayerInfoPacket.ControllerType = HandsControllerTypeConvert.FromController(value2.HandsController);
						sendCharacterPacket.PlayerInfoPacket.ItemId = value2.HandsController.Item?.Id;
						sendCharacterPacket.PlayerInfoPacket.IsStationary = value2.MovementContext.IsStationaryWeaponInHands;
					}
					server.SendGenericPacketToPeer(EGenericSubPacketType.SendCharacter, sendCharacterPacket, peer);
				}
			}
			else if (MissingIds != null)
			{
				notFoundIds.AddRange(MissingIds);
			}
			FikaGlobals.LogWarning($"[CharSync] host answered a character request from peer {peer.Id}: asked={value} found={num} raw={rawCount} answered=[{FormatCharacterIds(answeredIds)}] notFound=[{FormatCharacterIds(notFoundIds)}]", "HandleRequest");
		}

		private static string FormatCharacterIds(List<int> ids)
		{
			const int DisplayLimit = 32;
			if (ids == null || ids.Count == 0)
			{
				return "-";
			}
			if (ids.Count <= DisplayLimit)
			{
				return string.Join(",", ids);
			}
			return string.Join(",", ids.GetRange(0, DisplayLimit)) + ",...(" + (ids.Count - DisplayLimit) + " more)";
		}

		public void HandleResponse()
		{
		}

		public void Serialize(NetDataWriter writer)
		{
			writer.Put((ushort)MissingIds.Count);
			if (MissingIds.Count <= 0)
			{
				return;
			}
			foreach (int missingId in MissingIds)
			{
				writer.Put(missingId);
			}
		}
	}
}
