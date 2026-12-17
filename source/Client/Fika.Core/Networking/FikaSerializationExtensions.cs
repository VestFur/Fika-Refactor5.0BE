using System;
using System.Collections.Generic;
using System.IO;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.Airdrop;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using EFT.Weather;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.FirearmController;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.Player.Common.SubPackets;
using Fika.Core.Networking.Packets.World;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading;
using JsonType;
using UnityEngine;

namespace Fika.Core.Networking;

public static class FikaSerializationExtensions
{
	public static void PutPhysical(this NetDataWriter writer, PhysicalBase.StaminaStruct physical)
	{
		byte b = 0;
		if (physical.StaminaExhausted)
		{
			b |= 1;
		}
		if (physical.OxygenExhausted)
		{
			b |= 2;
		}
		if (physical.HandsExhausted)
		{
			b |= 4;
		}
		writer.Put(b);
	}

	public static PhysicalBase.StaminaStruct GetPhysical(this NetDataReader reader)
	{
		byte b = reader.GetByte();
		return new PhysicalBase.StaminaStruct
		{
			StaminaExhausted = ((b & 1) != 0),
			OxygenExhausted = ((b & 2) != 0),
			HandsExhausted = ((b & 4) != 0)
		};
	}

	public static void PutByteArray(this NetDataWriter writer, byte[] bytes)
	{
		int num = bytes.Length;
		writer.Put(num);
		if (num > 0)
		{
			writer.Put(bytes);
		}
	}

	public static void PutByteArray(this NetDataWriter writer, System.ReadOnlySpan<byte> bytes)
	{
		int length = bytes.Length;
		writer.Put(length);
		if (length > 0)
		{
			writer.Put(bytes);
		}
	}

	public static byte[] GetByteArray(this NetDataReader reader)
	{
		int num = reader.GetInt();
		if (num <= 0)
		{
			return System.Array.Empty<byte>();
		}
		byte[] array = new byte[num];
		reader.GetBytes(array, num);
		return array;
	}

	public static void CompressAndPutByteArray(this NetDataWriter writer, byte[] bytes)
	{
		writer.Put(bytes.Length);
		if (bytes.Length != 0)
		{
			writer.PutByteArray(NetworkUtils.CompressBytes(bytes));
		}
	}

	public static byte[] DecompressAndGetByteArray(this NetDataReader reader)
	{
		int num = reader.GetInt();
		if (num == 0)
		{
			return System.Array.Empty<byte>();
		}
		return NetworkUtils.DecompressBytes(reader.GetByteArray(), num);
	}

	public static void PutItem(this NetDataWriter writer, Item item)
	{
		ItemDescriptor target = ItemBinarySerializer.SerializeItem(item, FikaGlobals.SearchControllerSerializer);
		writer.PutEFTItemDescriptor(target);
	}

	public static Item GetItem(this NetDataReader reader)
	{
		return ItemBinarySerializer.DeserializeItem(reader.GetEFTItemDescriptor(), Singleton<ItemFactory>.Instance, new Il2CppSystem.Collections.Generic.Dictionary<MongoID, Item>());
	}

	public static Inventory GetInventoryFromEquipment(this NetDataReader reader)
	{
		return new InventoryDescriptor
		{
			Equipment = reader.GetEFTItemDescriptor()
		}.ToInventory();
	}

	public static void PutItemDescriptor(this NetDataWriter writer, ItemDescriptor descriptor)
	{
		NetDataWriter netDataWriter = new NetDataWriter(autoResize: true, 1024);
		netDataWriter.PutEFTItemDescriptor(descriptor);
		writer.CompressAndPutByteArray(netDataWriter.CopyData());
	}

	public static ItemDescriptor GetItemDescriptor(this NetDataReader reader)
	{
		return new NetDataReader(reader.DecompressAndGetByteArray()).GetEFTItemDescriptor();
	}

	public static Item GetAirdropItem(this NetDataReader reader)
	{
		Item item = ItemBinarySerializer.DeserializeItem(reader.GetEFTItemDescriptor(), Singleton<ItemFactory>.Instance, new Il2CppSystem.Collections.Generic.Dictionary<MongoID, Item>());
		LootData lootData = new LootData(new Il2CppSystem.Collections.Generic.List<JsonLootItem>
		{
			new JsonLootItem()
		});
		lootData[0].Item = item;
		System.Collections.Generic.List<Item> list = new System.Collections.Generic.List<Item>();
		foreach (JsonLootItem item2 in lootData)
		{
			list.Add(FikaGlobals.GetLootItemPositionItem(item2));
		}
		Il2CppSystem.Collections.Generic.List<ResourceKey> list2 = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
		foreach (Item item3 in list)
		{
			foreach (ResourceKey allResource in item3.Template.AllResources)
			{
				list2.Add(allResource);
			}
		}
		Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Online, list2, JobYieldPriority.Immediate, null, new CancellationToken()).HandleExceptions();
		return item;
	}

	public static void PutThrowableData(this NetDataWriter writer, System.Collections.Generic.List<SmokeGrenadeNetworkData> throwables)
	{
		writer.Put(throwables.Count);
		foreach (SmokeGrenadeNetworkData throwable in throwables)
		{
			writer.Put(throwable.Id);
			writer.PutUnmanaged(throwable.Position);
			writer.Put(throwable.Template);
			writer.Put(throwable.Time);
			writer.PutUnmanaged(throwable.Orientation);
			writer.Put(throwable.PlatformId);
		}
	}

	public static System.Collections.Generic.List<SmokeGrenadeNetworkData> GetThrowableData(this NetDataReader reader)
	{
		int num = reader.GetInt();
		System.Collections.Generic.List<SmokeGrenadeNetworkData> list = new System.Collections.Generic.List<SmokeGrenadeNetworkData>(num);
		for (int i = 0; i < num; i++)
		{
			SmokeGrenadeNetworkData item = new SmokeGrenadeNetworkData
			{
				Id = reader.GetString(),
				Position = reader.GetUnmanaged<Vector3>(),
				Template = reader.GetString(),
				Time = reader.GetInt(),
				Orientation = reader.GetUnmanaged<Quaternion>(),
				PlatformId = reader.GetShort()
			};
			list.Add(item);
		}
		return list;
	}

	public static void PutProfile(this NetDataWriter writer, Profile profile)
	{
		CreateRawProfilePayload(profile).WriteTo(writer);
	}

	public static RawProfilePayload CreateRawProfilePayload(Profile profile)
	{
		NetDataWriter netDataWriter = new NetDataWriter(autoResize: true, 1024);
		ProfileDescriptor profileDescriptor = new ProfileDescriptor(profile, FikaGlobals.SearchControllerSerializer);
		FikaGlobals.EnsureProfileNames(profileDescriptor);
		netDataWriter.PutEFTProfileDescriptor(profileDescriptor);
		byte[] bytes = netDataWriter.CopyData();
		return new RawProfilePayload
		{
			OriginalLength = bytes.Length,
			Compressed = bytes.Length == 0 ? System.Array.Empty<byte>() : NetworkUtils.CompressBytes(bytes).ToArray()
		};
	}

	public static Profile GetProfile(this NetDataReader reader)
	{
		return new Profile(new NetDataReader(reader.DecompressAndGetByteArray()).GetEFTProfileDescriptor());
	}

	public static Profile GetProfileAndKeepRaw(this NetDataReader reader, out RawProfilePayload raw)
	{
		int num = reader.GetInt();
		if (num == 0)
		{
			raw = new RawProfilePayload
			{
				OriginalLength = 0,
				Compressed = System.Array.Empty<byte>()
			};
			return null;
		}
		byte[] byteArray = reader.GetByteArray();
		raw = new RawProfilePayload
		{
			OriginalLength = num,
			Compressed = byteArray
		};
		return new Profile(new NetDataReader(NetworkUtils.DecompressBytes(byteArray, num)).GetEFTProfileDescriptor());
	}

	public static void PutInteractivesStates(this NetDataWriter writer, System.Collections.Generic.List<WorldInteractiveObject.InteractiveObjectStatusInfo> interactiveObjectsData)
	{
		writer.Put(interactiveObjectsData.Count);
		for (int i = 0; i < interactiveObjectsData.Count; i++)
		{
			writer.Put(interactiveObjectsData[i].NetId);
			writer.Put(interactiveObjectsData[i].State);
			writer.Put(interactiveObjectsData[i].IsBroken);
		}
	}

	public static System.Collections.Generic.List<WorldInteractiveObject.InteractiveObjectStatusInfo> GetInteractivesStates(this NetDataReader reader)
	{
		int num = reader.GetInt();
		System.Collections.Generic.List<WorldInteractiveObject.InteractiveObjectStatusInfo> list = new System.Collections.Generic.List<WorldInteractiveObject.InteractiveObjectStatusInfo>(num);
		for (int i = 0; i < num; i++)
		{
			WorldInteractiveObject.InteractiveObjectStatusInfo item = new WorldInteractiveObject.InteractiveObjectStatusInfo
			{
				NetId = reader.GetInt(),
				State = reader.GetByte(),
				IsBroken = reader.GetBool()
			};
			list.Add(item);
		}
		return list;
	}

	public static void PutLampStates(this NetDataWriter writer, System.Collections.Generic.Dictionary<int, byte> lampStates)
	{
		int count = lampStates.Count;
		writer.Put(count);
		foreach (System.Collections.Generic.KeyValuePair<int, byte> lampState in lampStates)
		{
			writer.Put(lampState.Key);
			writer.Put(lampState.Value);
		}
	}

	public static System.Collections.Generic.Dictionary<int, byte> GetLampStates(this NetDataReader reader)
	{
		int num = reader.GetInt();
		System.Collections.Generic.Dictionary<int, byte> dictionary = new System.Collections.Generic.Dictionary<int, byte>(num);
		for (int i = 0; i < num; i++)
		{
			dictionary.Add(reader.GetInt(), reader.GetByte());
		}
		return dictionary;
	}

	public static void PutWindowBreakerStates(this NetDataWriter writer, System.Collections.Generic.Dictionary<int, Vector3> windowBreakerStates)
	{
		int count = windowBreakerStates.Count;
		writer.Put(count);
		foreach (System.Collections.Generic.KeyValuePair<int, Vector3> windowBreakerState in windowBreakerStates)
		{
			writer.Put(windowBreakerState.Key);
			writer.PutUnmanaged(windowBreakerState.Value);
		}
	}

	public static System.Collections.Generic.Dictionary<int, Vector3> GetWindowBreakerStates(this NetDataReader reader)
	{
		int num = reader.GetInt();
		System.Collections.Generic.Dictionary<int, Vector3> dictionary = new System.Collections.Generic.Dictionary<int, Vector3>(num);
		for (int i = 0; i < num; i++)
		{
			dictionary.Add(reader.GetInt(), reader.GetUnmanaged<Vector3>());
		}
		return dictionary;
	}

	public static void PutMongoID(this NetDataWriter writer, MongoID mongoId)
	{
		if (mongoId == null)
		{
			writer.Put(0u);
			writer.Put(0uL);
		}
		else
		{
			writer.Put(mongoId._timeStamp);
			writer.Put(mongoId._counter);
		}
	}

	public static MongoID GetMongoID(this NetDataReader reader)
	{
		MongoID mongoID = new MongoID
		{
			_timeStamp = reader.GetUInt(),
			_counter = reader.GetULong()
		};
		mongoID._stringID = NetworkUtils.FormatMongoId(mongoID._timeStamp, mongoID._counter);
		mongoID.Init();
		return mongoID;
	}

	public static void PutNullableMongoID(this NetDataWriter writer, MongoID? mongoId)
	{
		writer.Put((object)mongoId != null);
		if ((object)mongoId != null)
		{
			writer.PutMongoID(mongoId);
		}
	}

	public static MongoID? GetNullableMongoID(this NetDataReader reader)
	{
		if (!reader.GetBool())
		{
			return null;
		}
		return reader.GetMongoID();
	}

	public static bool TryGetNullableMongoId(this NetDataReader reader, out MongoID? mongoId)
	{
		if (!reader.GetBool())
		{
			mongoId = null;
			return false;
		}
		mongoId = reader.GetMongoID();
		return true;
	}

	public static void PutTraderService(this NetDataWriter writer, TraderServiceAvailabilityData traderService)
	{
		writer.PutMongoID(traderService.TraderId);
		writer.PutEnum(traderService.ServiceType);
		writer.Put(traderService.CanAfford);
		writer.Put(traderService.WasPurchasedInThisRaid);
		writer.Put(traderService.ItemsToPay.Count);
		int value;
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<MongoID, int> item in traderService.ItemsToPay)
		{
			item.Deconstruct(out var key, out value);
			MongoID mongoId = key;
			int value2 = value;
			writer.PutMongoID(mongoId);
			writer.Put(value2);
		}
		int length = traderService.UniqueItems.Length;
		writer.Put(length);
		for (int i = 0; i < length; i++)
		{
			writer.PutMongoID(traderService.UniqueItems[i]);
		}
		writer.Put(traderService.SubServices.Count);
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> subService in traderService.SubServices)
		{
			subService.Deconstruct(out var key2, out value);
			string value3 = key2;
			int value4 = value;
			writer.Put(value3);
			writer.Put(value4);
		}
	}

	public static TraderServiceAvailabilityData GetTraderService(this NetDataReader reader)
	{
		TraderServiceAvailabilityData traderServiceAvailabilityData = new TraderServiceAvailabilityData
		{
			TraderId = reader.GetMongoID(),
			ServiceType = reader.GetEnum<ETraderServiceType>(),
			CanAfford = reader.GetBool(),
			WasPurchasedInThisRaid = reader.GetBool()
		};
		int num = reader.GetInt();
		traderServiceAvailabilityData.ItemsToPay = new Il2CppSystem.Collections.Generic.Dictionary<MongoID, int>(num);
		for (int i = 0; i < num; i++)
		{
			traderServiceAvailabilityData.ItemsToPay[reader.GetMongoID()] = reader.GetInt();
		}
		int num2 = reader.GetInt();
		traderServiceAvailabilityData.UniqueItems = new Il2CppReferenceArray<MongoID>(num2);
		for (int j = 0; j < num2; j++)
		{
			traderServiceAvailabilityData.UniqueItems[j] = reader.GetMongoID();
		}
		int num3 = reader.GetInt();
		traderServiceAvailabilityData.SubServices = new Il2CppSystem.Collections.Generic.Dictionary<string, int>(num3);
		for (int k = 0; k < num3; k++)
		{
			traderServiceAvailabilityData.SubServices[reader.GetString()] = reader.GetInt();
		}
		return traderServiceAvailabilityData;
	}

	public static byte[] SerializeHealthInfo(this Profile.HealthInfo health)
	{
		using MemoryStream memoryStream = new MemoryStream();
		using BinaryWriter binaryWriter = new BinaryWriter(memoryStream);
		binaryWriter.WriteValueInfo(health.Energy);
		binaryWriter.WriteValueInfo(health.Hydration);
		binaryWriter.WriteValueInfo(health.Temperature);
		binaryWriter.WriteValueInfo(health.Poison);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		binaryWriter.Write(1f);
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<EBodyPart, Profile.HealthInfo.BodyPartInfo> bodyPart in health.BodyParts)
		{
			bodyPart.Deconstruct(out var _, out var value);
			Profile.HealthInfo.ValueInfo health2 = value.Health;
			binaryWriter.Write(health2.Current <= health2.Minimum);
			binaryWriter.Write(health2.Current);
			binaryWriter.Write(health2.Maximum);
		}
		binaryWriter.Write((short)0);
		binaryWriter.Write((byte)42);
		return memoryStream.ToArray();
	}

	public static void WriteValueInfo(this BinaryWriter writer, Profile.HealthInfo.ValueInfo valueInfo)
	{
		writer.Write(valueInfo.Current);
		writer.Write(valueInfo.Minimum);
		writer.Write(valueInfo.Maximum);
	}

	public static void PutArtilleryStruct(this NetDataWriter writer, ArtilleryProjectileSyncPacket artilleryStruct)
	{
		writer.Put(artilleryStruct.id);
		writer.PutUnmanaged(artilleryStruct.position);
		writer.Put(artilleryStruct.explosion);
	}

	public static ArtilleryProjectileSyncPacket GetArtilleryStruct(this NetDataReader reader)
	{
		return new ArtilleryProjectileSyncPacket
		{
			id = reader.GetInt(),
			position = reader.GetUnmanaged<Vector3>(),
			explosion = reader.GetBool()
		};
	}

	public static void PutGrenadeStruct(this NetDataWriter writer, GrenadeSyncPacket grenadeStruct)
	{
		writer.Put(grenadeStruct.Id);
		writer.PutUnmanaged(grenadeStruct.Position);
		writer.PutUnmanaged(grenadeStruct.Rotation);
		writer.Put(grenadeStruct.CollisionNumber);
		writer.Put(grenadeStruct.Done);
		if (!grenadeStruct.Done)
		{
			writer.PutUnmanaged(grenadeStruct.Velocity);
			writer.PutUnmanaged(grenadeStruct.AngularVelocity);
		}
	}

	public static GrenadeSyncPacket GetGrenadeStruct(this NetDataReader reader)
	{
		GrenadeSyncPacket grenadeSyncPacket = new GrenadeSyncPacket
		{
			Id = reader.GetInt(),
			Position = reader.GetUnmanaged<Vector3>(),
			Rotation = reader.GetUnmanaged<Quaternion>(),
			CollisionNumber = reader.GetByte()
		};
		if (!reader.GetBool())
		{
			grenadeSyncPacket.Velocity = reader.GetUnmanaged<Vector3>();
			grenadeSyncPacket.AngularVelocity = reader.GetUnmanaged<Vector3>();
			return grenadeSyncPacket;
		}
		grenadeSyncPacket.Done = true;
		return grenadeSyncPacket;
	}

	public static void PutAirplaneDataPacketStruct(this NetDataWriter writer, SynchronizableObjectPacket airplaneDataPacketStruct)
	{
		writer.PutEnum(airplaneDataPacketStruct.ObjectType);
		writer.Put((byte)airplaneDataPacketStruct.ObjectId);
		switch (airplaneDataPacketStruct.ObjectType)
		{
		case SynchronizableObjectType.AirDrop:
			writer.PutUnmanaged(airplaneDataPacketStruct.Position);
			writer.PutUnmanaged(airplaneDataPacketStruct.Rotation);
			writer.Put(airplaneDataPacketStruct.Outdated);
			writer.Put(airplaneDataPacketStruct.IsStatic);
			writer.PutEnum(airplaneDataPacketStruct.PacketData.AirdropDataPacket.AirdropType);
			writer.PutEnum(airplaneDataPacketStruct.PacketData.AirdropDataPacket.FallingStage);
			writer.Put(airplaneDataPacketStruct.PacketData.AirdropDataPacket.SignalFire);
			writer.Put(airplaneDataPacketStruct.PacketData.AirdropDataPacket.UniqueId);
			break;
		case SynchronizableObjectType.AirPlane:
			writer.PutUnmanaged(airplaneDataPacketStruct.Position);
			writer.PutUnmanaged(airplaneDataPacketStruct.Rotation);
			writer.Put(airplaneDataPacketStruct.PacketData.AirplaneDataPacket.AirplanePercent);
			writer.Put(airplaneDataPacketStruct.Outdated);
			writer.Put(airplaneDataPacketStruct.IsStatic);
			break;
		case SynchronizableObjectType.Tripwire:
			writer.PutEnum(airplaneDataPacketStruct.PacketData.TripwireDataPacket.State);
			writer.PutUnmanaged(airplaneDataPacketStruct.Position);
			writer.PutUnmanaged(airplaneDataPacketStruct.Rotation);
			writer.Put(airplaneDataPacketStruct.IsActive);
			break;
		}
	}

	public static SynchronizableObjectPacket GetAirplaneDataPacketStruct(this NetDataReader reader)
	{
		SynchronizableObjectPacket synchronizableObjectPacket = new SynchronizableObjectPacket
		{
			ObjectType = reader.GetEnum<SynchronizableObjectType>(),
			ObjectId = reader.GetByte(),
			PacketData = new SynchronizableObjectPacket.Data()
		};
		SynchronizableObjectPacket.Data packetData = synchronizableObjectPacket.PacketData;
		switch (synchronizableObjectPacket.ObjectType)
		{
		case SynchronizableObjectType.AirDrop:
			synchronizableObjectPacket.Position = reader.GetUnmanaged<Vector3>();
			synchronizableObjectPacket.Rotation = reader.GetUnmanaged<Vector3>();
			synchronizableObjectPacket.Outdated = reader.GetBool();
			synchronizableObjectPacket.IsStatic = reader.GetBool();
			packetData.AirdropDataPacket = new AirdropDataPacket
			{
				AirdropType = reader.GetEnum<EAirdropType>(),
				FallingStage = reader.GetEnum<EAirdropFallingStage>(),
				SignalFire = reader.GetBool(),
				UniqueId = reader.GetInt()
			};
			break;
		case SynchronizableObjectType.AirPlane:
			synchronizableObjectPacket.Position = reader.GetUnmanaged<Vector3>();
			synchronizableObjectPacket.Rotation = reader.GetUnmanaged<Vector3>();
			packetData.AirplaneDataPacket = new AirplaneDataPacket
			{
				AirplanePercent = reader.GetInt()
			};
			synchronizableObjectPacket.Outdated = reader.GetBool();
			synchronizableObjectPacket.IsStatic = reader.GetBool();
			break;
		case SynchronizableObjectType.Tripwire:
			packetData.TripwireDataPacket = new TripwireDataPacket
			{
				State = reader.GetEnum<ETripwireState>()
			};
			synchronizableObjectPacket.Position = reader.GetUnmanaged<Vector3>();
			synchronizableObjectPacket.Rotation = reader.GetUnmanaged<Vector3>();
			synchronizableObjectPacket.IsActive = reader.GetBool();
			break;
		}
		synchronizableObjectPacket.PacketData = packetData;
		return synchronizableObjectPacket;
	}

	public static void PutPlayerInfoPacket(this NetDataWriter writer, PlayerInfoPacket packet)
	{
		if (packet.RawProfile != null && packet.RawProfile.Compressed != null)
		{
			packet.RawProfile.WriteTo(writer);
		}
		else
		{
			writer.PutProfile(packet.Profile);
		}
		writer.PutMongoID(packet.ControllerId);
		writer.PutNullableMongoID(packet.ItemId);
		writer.PutByteArray(packet.HealthByteArray ?? System.Array.Empty<byte>());
		writer.Put(packet.FirstOperationId);
		writer.PutEnum(packet.ControllerType);
		byte b = 0;
		if (packet.IsStationary)
		{
			b |= 1;
		}
		if (packet.IsZombie)
		{
			b |= 2;
		}
		writer.Put(b);
	}

	public static PlayerInfoPacket GetPlayerInfoPacket(this NetDataReader reader)
	{
		Profile profileAndKeepRaw = reader.GetProfileAndKeepRaw(out var raw);
		PlayerInfoPacket result = new PlayerInfoPacket
		{
			Profile = profileAndKeepRaw,
			RawProfile = raw,
			ControllerId = reader.GetMongoID(),
			ItemId = reader.GetNullableMongoID(),
			HealthByteArray = reader.GetByteArray(),
			FirstOperationId = reader.GetUShort(),
			ControllerType = reader.GetEnum<EHandsControllerType>()
		};
		byte b = reader.GetByte();
		result.IsStationary = (b & 1) != 0;
		result.IsZombie = (b & 2) != 0;
		return result;
	}

	public static void PutWeatherClass(this NetDataWriter writer, WeatherNode weatherClass)
	{
		writer.Put(weatherClass.Time);
		writer.PutUnmanaged(weatherClass.MainWindDirection);
		writer.PutUnmanaged(weatherClass.MainWindPosition);
		writer.PutUnmanaged(weatherClass.TopWindDirection);
		writer.PutUnmanaged(weatherClass.TopWindPosition);
		writer.Put(weatherClass.AtmospherePressure);
		writer.Put(weatherClass.Cloudness);
		writer.Put(weatherClass.GlobalFogDensity);
		writer.Put(weatherClass.GlobalFogHeight);
		writer.Put(weatherClass.LyingWater);
		writer.Put(weatherClass.Rain);
		writer.Put(weatherClass.RainRandomness);
		writer.Put(weatherClass.ScaterringFogDensity);
		writer.Put(weatherClass.ScaterringFogHeight);
		writer.Put(weatherClass.Temperature);
		writer.Put(weatherClass.Turbulence);
		writer.Put(weatherClass.Wind);
		writer.Put(weatherClass.WindDirection);
	}

	public static WeatherNode GetWeatherClass(this NetDataReader reader)
	{
		return new WeatherNode
		{
			Time = reader.GetLong(),
			MainWindDirection = reader.GetUnmanaged<Vector2>(),
			MainWindPosition = reader.GetUnmanaged<Vector2>(),
			TopWindDirection = reader.GetUnmanaged<Vector2>(),
			TopWindPosition = reader.GetUnmanaged<Vector2>(),
			AtmospherePressure = reader.GetFloat(),
			Cloudness = reader.GetFloat(),
			GlobalFogDensity = reader.GetFloat(),
			GlobalFogHeight = reader.GetFloat(),
			LyingWater = reader.GetFloat(),
			Rain = reader.GetFloat(),
			RainRandomness = reader.GetFloat(),
			ScaterringFogDensity = reader.GetFloat(),
			ScaterringFogHeight = reader.GetFloat(),
			Temperature = reader.GetFloat(),
			Turbulence = reader.GetFloat(),
			Wind = reader.GetFloat(),
			WindDirection = reader.GetInt()
		};
	}

	public static void PutCorpseSyncPacket(this NetDataWriter writer, CorpseSyncPackets packet)
	{
		writer.PutEFTItemDescriptor(packet.InventoryDescriptor);
		writer.PutUnmanaged(packet.Direction);
		writer.PutUnmanaged(packet.Point);
		writer.Put(packet.Force);
		writer.PutEnum(packet.BodyPartColliderType);
		writer.PutEnum(packet.ItemSlot);
	}

	public static CorpseSyncPackets GetCorpseSyncPacket(this NetDataReader reader)
	{
		return new CorpseSyncPackets
		{
			InventoryDescriptor = reader.GetEFTItemDescriptor(),
			Direction = reader.GetUnmanaged<Vector3>(),
			Point = reader.GetUnmanaged<Vector3>(),
			Force = reader.GetFloat(),
			BodyPartColliderType = reader.GetEnum<EBodyPartColliderType>(),
			ItemSlot = reader.GetEnum<EquipmentSlot>()
		};
	}

	public static void PutRagdollStruct(this NetDataWriter writer, CorpseSyncPacket packet)
	{
		writer.Put(packet.Id);
		writer.PutUnmanaged(packet.Position);
		writer.Put(packet.Done);
		if (packet.Done)
		{
			CorpseTransformSyncs transformSyncs = packet.TransformSyncs;
			for (int i = 0; i < 12; i++)
			{
				writer.PutUnmanaged(transformSyncs.Get(i).Position);
				writer.PutUnmanaged(transformSyncs.Get(i).Rotation);
			}
		}
	}

	public static CorpseSyncPacket GetRagdollStruct(this NetDataReader reader)
	{
		CorpseSyncPacket result = new CorpseSyncPacket
		{
			Id = reader.GetInt(),
			Position = reader.GetUnmanaged<Vector3>(),
			Done = reader.GetBool()
		};
		if (result.Done)
		{
			for (int i = 0; i < 12; i++)
			{
				result.TransformSyncs.Set(i, new TransformSync
				{
					Position = reader.GetUnmanaged<Vector3>(),
					Rotation = reader.GetUnmanaged<Quaternion>()
				});
			}
		}
		return result;
	}

	public static void PutLootSyncStruct(this NetDataWriter writer, EFT.LootSyncPacket packet)
	{
		writer.Put(packet.Id);
		writer.PutUnmanaged(packet.Position);
		writer.PutUnmanaged(packet.Rotation);
		writer.Put(packet.Done);
		if (!packet.Done)
		{
			writer.PutUnmanaged(packet.Velocity);
			writer.PutUnmanaged(packet.AngularVelocity);
		}
	}

	public static EFT.LootSyncPacket GetLootSyncStruct(this NetDataReader reader)
	{
		EFT.LootSyncPacket result = new EFT.LootSyncPacket
		{
			Id = reader.GetInt(),
			Position = reader.GetUnmanaged<Vector3>(),
			Rotation = reader.GetUnmanaged<Quaternion>(),
			Done = reader.GetBool()
		};
		if (!result.Done)
		{
			result.Velocity = reader.GetUnmanaged<Vector3>();
			result.AngularVelocity = reader.GetUnmanaged<Vector3>();
		}
		return result;
	}

	public static void PutPackedFloat(this NetDataWriter writer, float value, float min, float max, EFloatCompression compression = EFloatCompression.Low)
	{
		float num = Mathf.Clamp(value, min, max);
		int num2 = (1 << (int)compression) - 1;
		int num3 = Mathf.RoundToInt((num - min) / (max - min) * (float)num2);
		if (compression == EFloatCompression.High)
		{
			writer.Put((byte)num3);
		}
		else
		{
			writer.Put((ushort)num3);
		}
	}

	public static float GetPackedFloat(this NetDataReader reader, float min, float max, EFloatCompression compression = EFloatCompression.Low)
	{
		int num = (1 << (int)compression) - 1;
		int num2 = ((compression != EFloatCompression.High) ? reader.GetUShort() : reader.GetByte());
		float num3 = (float)num2 / (float)num;
		return min + num3 * (max - min);
	}

	public static void PutPackedInt(this NetDataWriter writer, int value, int minValue, int maxValue)
	{
		int num = Mathf.Clamp(value, minValue, maxValue) - minValue;
		int num2 = maxValue - minValue;
		float num3 = (float)num / (float)num2;
		byte value2 = (byte)Mathf.Clamp((int)(0f + num3 * 255f), 0, 255);
		writer.Put(value2);
	}

	public static int GetPackedInt(this NetDataReader reader, int minTarget, int maxTarget)
	{
		int num = Mathf.Clamp(reader.GetByte(), 0, 255);
		float num2 = maxTarget - minTarget;
		float num3 = (float)num / 255f;
		return (int)((float)minTarget + num3 * num2);
	}

	public static void PutHeadRotation(this NetDataWriter writer, Vector2 rotation)
	{
		writer.PutPackedFloat(rotation.x, -50f, 20f, EFloatCompression.High);
		writer.PutPackedFloat(rotation.y, -40f, 40f, EFloatCompression.High);
	}

	public static Vector2 GetHeadRotation(this NetDataReader reader)
	{
		return new Vector2
		{
			x = reader.GetPackedFloat(-50f, 20f, EFloatCompression.High),
			y = reader.GetPackedFloat(-40f, 40f, EFloatCompression.High)
		};
	}

	public static void PutMovementDirection(this NetDataWriter writer, Vector2 movementDirection)
	{
		writer.PutPackedFloat(movementDirection.x, -1f, 1f, EFloatCompression.High);
		writer.PutPackedFloat(movementDirection.y, -1f, 1f, EFloatCompression.High);
	}

	public static Vector2 GetMovementDirection(this NetDataReader reader)
	{
		return new Vector2
		{
			x = reader.GetPackedFloat(-1f, 1f, EFloatCompression.High),
			y = reader.GetPackedFloat(-1f, 1f, EFloatCompression.High)
		};
	}

	public static void PutRotation(this NetDataWriter writer, Vector2 rotation)
	{
		writer.Put(rotation.x);
		writer.PutPackedFloat(rotation.y, -90f, 90f, EFloatCompression.High);
	}

	public static void PutGameDateTime(this NetDataWriter writer, GameDateTime gameDateTime)
	{
		writer.Put(gameDateTime.StatedRealDateTime.ToBinary());
		writer.Put(gameDateTime.StatedGameDateTime.ToBinary());
		writer.Put(gameDateTime.TimeFactor);
		writer.Put(gameDateTime.TimeFactorMod);
	}

	public static GameDateTime GetGameDateTime(this NetDataReader reader)
	{
		return new GameDateTime(new Il2CppSystem.DateTime(System.DateTime.FromBinary(reader.GetLong()).Ticks), new Il2CppSystem.DateTime(System.DateTime.FromBinary(reader.GetLong()).Ticks), reader.GetFloat())
		{
			TimeFactorMod = reader.GetFloat()
		};
	}

	public static Vector2 GetRotation(this NetDataReader reader)
	{
		return new Vector2
		{
			x = reader.GetFloat(),
			y = reader.GetPackedFloat(-90f, 90f, EFloatCompression.High)
		};
	}

	public static void PutTimeSpan(this NetDataWriter writer, System.TimeSpan target)
	{
		writer.Put(target.Ticks);
	}

	public static System.TimeSpan GetTimeSpan(this NetDataReader reader)
	{
		return new System.TimeSpan(reader.GetLong());
	}

	public static void PutFirearmSubPacket(this NetDataWriter writer, ISubPacket packet, EFirearmSubPacketType type)
	{
		switch (type)
		{
		case EFirearmSubPacketType.ShotInfo:
		case EFirearmSubPacketType.ChangeFireMode:
		case EFirearmSubPacketType.ToggleAim:
		case EFirearmSubPacketType.ToggleLightStates:
		case EFirearmSubPacketType.ToggleScopeStates:
		case EFirearmSubPacketType.ToggleInventory:
		case EFirearmSubPacketType.ReloadMag:
		case EFirearmSubPacketType.QuickReloadMag:
		case EFirearmSubPacketType.ReloadWithAmmo:
		case EFirearmSubPacketType.CylinderMag:
		case EFirearmSubPacketType.ReloadLauncher:
		case EFirearmSubPacketType.ReloadBarrels:
		case EFirearmSubPacketType.Grenade:
		case EFirearmSubPacketType.CompassChange:
		case EFirearmSubPacketType.Knife:
		case EFirearmSubPacketType.FlareShot:
		case EFirearmSubPacketType.RocketShot:
		case EFirearmSubPacketType.RollCylinder:
		case EFirearmSubPacketType.LeftStanceChange:
			packet.Serialize(writer);
			break;
		default:
			FikaGlobals.LogError("Type was outside of bounds!", "PutFirearmSubPacket");
			break;
		case EFirearmSubPacketType.ExamineWeapon:
		case EFirearmSubPacketType.CheckAmmo:
		case EFirearmSubPacketType.CheckChamber:
		case EFirearmSubPacketType.CheckFireMode:
		case EFirearmSubPacketType.ToggleLauncher:
		case EFirearmSubPacketType.Loot:
		case EFirearmSubPacketType.CancelGrenade:
		case EFirearmSubPacketType.ReloadBoltAction:
		case EFirearmSubPacketType.UnderbarrelSightingRangeUp:
		case EFirearmSubPacketType.UnderbarrelSightingRangeDown:
		case EFirearmSubPacketType.ToggleBipod:
			break;
		}
	}

	public static IRequestPacket GetRequestSubPacket(this NetDataReader reader, ERequestSubPacketType type)
	{
		switch (type)
		{
		case ERequestSubPacketType.SpawnPoint:
			return new RequestSubPackets.SpawnPointRequest(reader);
		case ERequestSubPacketType.Weather:
			return new RequestSubPackets.WeatherRequest(reader);
		case ERequestSubPacketType.Exfiltration:
			return new RequestSubPackets.ExfiltrationRequest(reader);
		case ERequestSubPacketType.TraderServices:
			return new RequestSubPackets.TraderServicesRequest(reader);
		case ERequestSubPacketType.CharacterSync:
			return new RequestSubPackets.RequestCharactersPacket(reader);
		default:
			FikaGlobals.LogError("Type was outside of bounds!", "GetRequestSubPacket");
			return null;
		}
	}
}
