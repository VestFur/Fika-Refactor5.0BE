// © 2026 Lacyway All Rights Reserved

using System;
using Comfort.Common;
using Fika.Core.Main.Utils;

namespace Fika.Core.Main.BotClasses;

public sealed class BotInventoryOperationHandler : IDisposable
{
    private BotInventoryController _inventoryController;
    public EFT.InventoryLogic.Operations.AbstractOperation Operation;
    public Callback Callback;

    public Callback HandleResultDelegate;

    public bool Completed { get; private set; }

    private bool _dispatching;

    private uint _generation;

    public static BotInventoryOperationHandler CreateInstance()
    {
        return new BotInventoryOperationHandler();
    }

    private BotInventoryOperationHandler()
    {
    }

    public void Set(BotInventoryController controller, EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
    {
        _inventoryController = controller;
        Operation = operation;
        Callback = callback;
        Completed = false;
        _dispatching = true;
        var generation = unchecked(++_generation);
        HandleResultDelegate = (Callback)(result => HandleResult(generation, result));
    }

    private void HandleResult(uint generation, IResult result)
    {
        // 这个池化处理器早先使用时的原生完成回调，
        // 不得在处理器被复用后完成较新的操作。
        if (generation != _generation || Completed)
        {
            return;
        }
        Completed = true;
        var controller = _inventoryController;
        try
        {
            if (result.Failed)
            {
                FikaGlobals.LogWarning($"BotInventoryOperationHandler: Operation has failed! Controller: {controller?.Name}, Operation ID: {Operation.Id}, Operation: {LogSafe.Ref(Operation)}, Error: {result.Error}");
            }

            Callback?.Invoke(result);
        }
        finally
        {
            if (!_dispatching)
            {
                controller?.ReturnHandler(this);
            }
        }
    }

    // Execute 可能同步完成。保持操作与回调存活，
    // 直到完成回调到达（或已被显式丢弃）。
    public void FinishDispatch()
    {
        if (!_dispatching)
        {
            return;
        }
        _dispatching = false;
        if (Completed)
        {
            _inventoryController?.ReturnHandler(this);
        }
    }

    public void CancelDispatch()
    {
        // 在 Execute 抛出异常或操作被拒绝之后，原生回调仍可能到达。
        // 它不得触碰这个池化实例。
        unchecked { ++_generation; }
        Completed = true;
        _dispatching = false;
        _inventoryController?.ReturnHandler(this);
    }

    public void Dispose()
    {
        _inventoryController = null;
        Operation = null;
        Callback = null;
        HandleResultDelegate = null;
        _dispatching = false;
    }
}
