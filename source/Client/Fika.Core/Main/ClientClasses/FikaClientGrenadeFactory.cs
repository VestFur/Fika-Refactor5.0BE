using EFT;

namespace Fika.Core.Main.ClientClasses;

public class FikaClientGrenadeFactory : GrenadeFactory
{

    public FikaClientGrenadeFactory(System.IntPtr pointer) : base(pointer) { }

    public FikaClientGrenadeFactory() : this(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<FikaClientGrenadeFactory>())
    {
        Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this);
        Il2CppInterop.Runtime.Injection.ClassInjector.InvokeBaseConstructor<GrenadeFactory>(this, []);
    }


    public override Grenade AddGrenade(GameObject gameObject)
    {
        return gameObject.AddComponent<FikaClientGrenade>();
    }

    public override SmokeGrenade AddSmokeGrenade(GameObject gameObject)
    {
        return gameObject.AddComponent<FikaClientSmokeGrenade>();
    }

    public override StunGrenade AddStunGrenade(GameObject gameObject)
    {
        return gameObject.AddComponent<FikaClientStunGrenade>();
    }

    // [48982] EFT 1.3.5 删除了 TearGasGrenade / ObservedTearGasGrenade，
    // 基类 GrenadeFactory 也没有 AddTearGasGrenade 了（现存 AddGrenade/AddSmokeGrenade/
    // AddStunGrenade/AddVolumetricGrenade）。此 override 无处可挂，整段移除。
}

