using System;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;

namespace Fika.Core.Networking;

public sealed class InventoryOperationHandler : IDisposable
{
	public Callback HandleResultDelegate;

	public OperationCreationResult OperationResult;

	private ushort _operationId;

	private int _netId;

	private NetPeer _peer;

	private FikaServer _server;

	private byte[] _relayPayload;

	private uint _generation;

	private bool _dispatching;

	public bool Completed { get; private set; }

	public bool TerminalStatusReported { get; private set; }

	public void Set(OperationCreationResult operationResult, ushort operationId, int netId, NetPeer peer, FikaServer server)
	{
		OperationResult = operationResult;
		_operationId = operationId;
		_netId = netId;
		_peer = peer;
		_server = server;
		Completed = false;
		TerminalStatusReported = false;
		_dispatching = true;
		uint generation = ++_generation;
		HandleResultDelegate = (Action<IResult>)((IResult result) =>
		{
			HandleResult(generation, result);
		});
	}

	private InventoryOperationHandler()
	{
	}

	public static InventoryOperationHandler CreateInstance()
	{
		return new InventoryOperationHandler();
	}

	public void SetRelayPayload(byte[] payload)
	{
		_relayPayload = payload;
	}

	private void HandleResult(uint generation, IResult result)
	{
		if (generation != _generation || Completed)
		{
			return;
		}
		Completed = true;
		try
		{
			if (!result.Succeed)
			{
				FikaGlobals.LogError("Error in operation: " + (result.Error ?? "An unknown error has occured"), "HandleResult");
				_server.SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(_netId, _operationId, EOperationStatus.Failed, result.Error ?? "An unknown error has occured"), _peer);
				TerminalStatusReported = true;
				_server.SendInventoryResyncToPeer(_netId, _operationId, _peer);
				ResyncInventoryIdPacket packet = _server.CreateResyncInventoryIdPacket(_netId);
				_server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, _peer);
				return;
			}
			try
			{
				_server.RelayInventoryOperation(_relayPayload, _peer);
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"Failed to relay accepted inventory operation {_operationId}: {value}", "HandleResult");
			}
			_server.SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(_netId, _operationId, EOperationStatus.Succeeded), _peer);
			TerminalStatusReported = true;
		}
		finally
		{
			if (!_dispatching)
			{
				_server.ReturnHandler(this);
			}
		}
	}

	public void FinishDispatch()
	{
		if (_dispatching)
		{
			_dispatching = false;
			if (Completed)
			{
				_server.ReturnHandler(this);
			}
		}
	}

	public void Cancel()
	{
		if (!Completed)
		{
			_generation++;
			Completed = true;
			if (!_dispatching)
			{
				_server.ReturnHandler(this);
			}
		}
	}

	public void Dispose()
	{
		OperationResult = null;
		_operationId = 0;
		_netId = 0;
		_peer = null;
		_server = null;
		_relayPayload = null;
		HandleResultDelegate = null;
		_dispatching = false;
	}
}
