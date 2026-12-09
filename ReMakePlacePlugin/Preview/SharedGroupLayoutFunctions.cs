using System;
using System.Text;
using Dalamud.Utility.Signatures;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using FFXIVClientStructs.FFXIV.Client.System.Memory;

using LayoutTransform = FFXIVClientStructs.FFXIV.Client.LayoutEngine.Transform;

namespace ReMakePlacePlugin.Preview;

public unsafe class SharedGroupLayoutFunctions
{
    internal delegate SharedGroupLayoutInstance* CreateDelegate(short layerKey, int a2, LayoutTransform* transform, byte* path, byte* a5, bool active, int objectIndex, int a8, nint a9, nint a10);
    internal delegate bool ReadyToStainDelegate(SharedGroupLayoutInstance* self);
    internal delegate bool TryLoadMaterialDelegate(SharedGroupLayoutInstance* self, long slot, ushort key);
    internal delegate bool TryLoadSubMaterialDelegate(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort subKey);
    internal delegate bool TryLoadAquariumDataDelegate(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort size);
    
    [Signature("E8 ?? ?? ?? ?? 48 0F BF F3 48 8B C8")]
    internal CreateDelegate? CreateInternal = null;

    [Signature("40 56 48 83 EC ?? 8B 91 ?? ?? ?? ?? 48 8B F1 C1 E2 ?? C1 FA ?? 85 D2 74 ?? 83 EA ?? 74 ?? 83 EA ?? 74 ?? B0")]
    internal ReadyToStainDelegate? ReadyToStainInternal = null;
    
    [Signature("E8 ?? ?? ?? ?? 8B D7 45 33 C9")]
    internal TryLoadMaterialDelegate? TryLoadMaterialInternal = null; // Hard to name, but uses the keys provided by VaseFlower sheet

    [Signature("E8 ?? ?? ?? ?? 41 0F B6 47 ?? 0F AB F8")]
    internal TryLoadSubMaterialDelegate? TryLoadSubMaterialInternal = null;

    [Signature("E8 ?? ?? ?? ?? EB ?? E8 ?? ?? ?? ?? 8B D7")]
    internal TryLoadAquariumDataDelegate? TryLoadAquariumDataInternal = null;
    
    public SharedGroupLayoutFunctions()
    {
        Svc.Hook.InitializeFromAttributes(this);
    }
    
    public SharedGroupLayoutInstance* Create(LayoutTransform transform, string path)
    {
        if (CreateInternal is null)
            throw new InvalidOperationException("CreateLayoutInstance sig was not found!");
        
        Span<byte> buffer = stackalloc byte[Encoding.UTF8.GetByteCount(path) + 1];
        int written = Encoding.UTF8.GetBytes(path, buffer);
        buffer[written] = 0;

        fixed (byte* pathPtr = buffer)
        {
            return CreateInternal(-1, 0, &transform, pathPtr, null, true, 0, 11, 0, 0);
        }
    }

    public bool ReadyToStain(SharedGroupLayoutInstance* self)
    {
        if (ReadyToStainInternal == null)
            throw new InvalidOperationException("ReadyToStain sig was not found!");
        
        return ReadyToStainInternal(self);
    }

    /// <summary>
    /// Loads material's onto an SGB. Namely; wallpapers, paintings, flowers, and fish prints.
    /// </summary>
    /// <param name="self">The group to load onto</param>
    /// <param name="slot">The child slot to load into</param>
    /// <param name="key">Key for the material, found via the VaseFlower sheet</param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public bool TryLoadMaterial(SharedGroupLayoutInstance* self, long slot, ushort key)
    {
        if (TryLoadMaterialInternal == null)
            throw new InvalidOperationException("TryLoadMaterial sig was not found!");
        
        return TryLoadMaterialInternal(self, slot, key);
    }

    public bool TryLoadSubMaterial(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort subKey)
    {
        if (TryLoadSubMaterialInternal == null)
            throw new InvalidOperationException("TryLoadSubMaterial sig was not found!");
        
        return TryLoadSubMaterialInternal(self, slot, key, subKey);
    }

    public bool TryLoadAquariumData(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort size)
    {
        if (TryLoadAquariumDataInternal == null)
            throw new InvalidOperationException("TryLoadAquariumData sig was not found!");
        
        return TryLoadAquariumDataInternal(self, slot, key, size);
    }
}
