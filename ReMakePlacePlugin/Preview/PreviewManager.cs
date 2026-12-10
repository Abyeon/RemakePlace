using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using Dalamud.Game.ClientState;
using ECommons;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets;
using ReMakePlacePlugin.Objects;
using HousingFurniture = FFXIVClientStructs.FFXIV.Client.Game.HousingFurniture;

namespace ReMakePlacePlugin.Preview;

public class PreviewManager : IDisposable
{
    public readonly Dictionary<uint, SharedGroup> Furniture = [];
    public bool IsPreviewing { get; private set; }
    
    private CancellationTokenSource _cts = new();
    private ReMakePlacePlugin Plugin { get; }
    
    private FileSystemWatcher SaveWatcher { get; }

    public PreviewManager(ReMakePlacePlugin plugin)
    {
        Svc.ClientState.ZoneInit += OnZoneInit;
        Plugin = plugin;

        SaveWatcher = new FileSystemWatcher();
        SaveWatcher.NotifyFilter = NotifyFilters.LastWrite;
        SaveWatcher.Changed += OnFileSaved;
    }

    private void OnFileSaved(object sender, FileSystemEventArgs e)
    {
        if (!IsPreviewing) return;
        Svc.Framework.Run(() =>
        {
            Clear();
            PreviewLayout(true);
        });
    }

    private void OnZoneInit(ZoneInitEventArgs obj)
    {
        IsPreviewing = false;
        _cachedFurnitureStates.Clear();
        Clear();
    }
    
    private readonly Dictionary<int, FurnitureState> _cachedFurnitureStates = new();

    private bool _furnitureShowing = true;
    
    /// <summary>
    /// Toggles the current furniture's visibility while retaining player interaction.
    /// </summary>
    /// <param name="enabled">Whether the furniture should be visible</param>
    public unsafe void ToggleRealFurniture(bool enabled)
    {
        HousingManager* man = HousingManager.Instance();
        if (man is null) return;

        HousingFurnitureManager* furnMan = man->GetFurnitureManager();
        if (furnMan is null) return;

        GameObjectManager* gameObjectManager = GameObjectManager.Instance();
        if (gameObjectManager is null) return;

        // Toggle event npcs
        foreach (Pointer<GameObject> obj in gameObjectManager->Objects.IndexSorted)
        {
            if (obj.IsNull) continue;
            if (obj.Value->GetObjectKind() != ObjectKind.EventNpc) continue;
            obj.Value->SetVisibility((byte)(enabled ? 0 : 1));
        }
        
        ref var arr = ref furnMan->ObjectManager.ObjectArray;
        int max = Math.Min(arr.Objects.Length, arr.ObjectCount);
        foreach (Pointer<HousingFurniture> ptr in furnMan->FurnitureVector)
        {
            if (ptr.IsNull) continue;
            
            int index = ptr.Value->Index;
            if ((uint)index >= (uint)max) continue;
            
            var obj = (HousingObject*)arr.Objects[index].Value;
            if (obj == null) continue;
            
            SharedGroupLayoutInstance* group = obj->SharedGroupLayoutInstance;
            if (group == null) continue;

            switch (enabled)
            {
                case true:
                    if (!_cachedFurnitureStates.TryGetValue(index, out var state))
                    {
                        group->SetActive(true);
                        break;
                    }
                    
                    state.ApplyStateTo(obj);
                    break;
                case false:
                    _cachedFurnitureStates.Add(index, new FurnitureState(obj));
                    
                    group->SetActive(false);
                    group->SetColliderActive(true); // cool that this works :D
                    break;
            }
        }
        
        // Clear the cached furniture after stopping preview
        if (enabled) _cachedFurnitureStates.Clear();
        _furnitureShowing = enabled;
    }
    
    /// <summary>
    /// Preview all the items in the current housing layout.
    /// </summary>
    public void PreviewLayout(bool ignoreCurrentFurniture = false)
    {
        SaveLayoutManager.ImportLayout(Plugin.Config.SaveLocation);

        SaveWatcher.EnableRaisingEvents = false;
        SaveWatcher.Path = Path.GetDirectoryName(Plugin.Config.SaveLocation) ?? throw new InvalidOperationException();
        SaveWatcher.Filter = Path.GetFileName(Plugin.Config.SaveLocation);
        SaveWatcher.EnableRaisingEvents = true;
        
        if (!CheckModeForPreview()) return;
        
        if (Memory.Instance.GetCurrentTerritory() == Memory.HousingArea.Indoors)
        {
            var queue = new Queue<HousingItem>(Plugin.InteriorItemList);
            if (!ignoreCurrentFurniture) ToggleRealFurniture(false);
            Svc.Framework.RunOnTick(() => PreviewInteriorItems(queue), cancellationToken: _cts.Token);
        }
        else if (Memory.Instance.GetCurrentTerritory() == Memory.HousingArea.Outdoors)
        {
            Plugin.GetPlotLocation(); // update current plot
            var queue = new Queue<HousingItem>(Plugin.ExteriorItemList);
            Svc.Framework.RunOnTick(() => PreviewExteriorItems(queue), cancellationToken: _cts.Token);
        }

        IsPreviewing = true;
    }

    /// <summary>
    /// Spawns the furniture for the given path.
    /// </summary>
    /// <param name="furniture">The row reference for the furniture</param>
    /// <param name="position">Position to spawn furniture</param>
    /// <param name="rotation">Rotation of the furniture</param>
    /// <param name="stain">RowId for the stain to use</param>
    /// <param name="materialItem">The Item rowId for the material used (Wallpaper, paintings, etc.)</param>
    /// <param name="variant">Whether this item has been toggled to a different state (plays timeline index 1)</param>
    public void PreviewItem(FurnitureRef furniture, Vector3 position, float rotation, byte stain, uint materialItem, bool variant)
    {
        if (materialItem != 0)
        {
            ushort materialKey = GetMaterialKey(materialItem);
            if (materialKey != 0)
            {
                Add(new SharedGroup(furniture, _cts.Token)
                {
                    MaterialKey = materialKey,
                    Position = position,
                    Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation),
                    Variant = variant
                });

                return;
            }
        }
        
        if (stain != 0 && Svc.Data.GetExcelSheet<Stain>().TryGetRow(stain, out var row))
        {
            Add(new SharedGroup(furniture, _cts.Token)
            {
                Color = Utils.StainToVector4(row.Color),
                Position = position,
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation),
                Variant = variant
            });

            return;
        }

        Add(new SharedGroup(furniture, _cts.Token)
        {
            Position = position,
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation),
            Variant = variant
        });
    }

    private static ushort GetMaterialKey(uint materialItem)
    {
        return Svc.Data.GetExcelSheet<VaseFlower>().FirstOr0(p => p.Item.RowId == materialItem).Unknown0;
    }

    /// <summary>
    /// Preview a queue of interior housing items
    /// </summary>
    /// <param name="queue"></param>
    public void PreviewInteriorItems(Queue<HousingItem> queue)
    {
        if (queue.Count == 0) return;
        while (queue.TryDequeue(out var item))
        {
            if (HousingData.Instance.TryGetFurnitureByItemId(item.ItemKey, out var furniture))
            {
                PreviewItem(new FurnitureRef(furniture), item.GetLocation(), item.Rotate, item.Stain, item.MaterialItemKey, item.IsConsumed);
            }
            else
            {
                Svc.Log.Error($"Cannot identify item: {item.Name}");
            }
        }
    }
    
    /// <summary>
    /// Preview a queue of exterior items. This rotates the items for the plot the player is in.
    /// </summary>
    /// <param name="queue"></param>
    public void PreviewExteriorItems(Queue<HousingItem> queue)
    {
        if (queue.Count == 0) return;
        while (queue.TryDequeue(out var item))
        {
            if (HousingData.Instance.TryGetYardObjectByItemId(item.ItemKey, out var furniture))
            {
                var rotateVector = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -ReMakePlacePlugin.PlotLocation.rotation);
                var position = Vector3.Transform(item.GetLocation(), rotateVector) + ReMakePlacePlugin.PlotLocation.ToVector();
                float rotation = item.Rotate - ReMakePlacePlugin.PlotLocation.rotation;
                
                PreviewItem(new FurnitureRef(furniture), position, rotation, item.Stain, item.MaterialItemKey, item.IsConsumed);
            }
            else
            {
                Svc.Log.Error($"Cannot identify item: {item.Name}");
            }
        }
    }
    
    public static unsafe bool CheckModeForPreview()
    {
        HousingModule* module = Memory.Instance.HousingModule;
        if (module->IsIndoors())
            return true;

        // Returns false if not in a plot, true if in a plot.
        return !module->IsOutdoors() || (byte)(module->currentTerritory->Plot + 1) != 0;
    }

    public SharedGroup this[uint id] => Furniture[id];

    public void Add(SharedGroup sharedGroup) => Add(sharedGroup.Id, sharedGroup);
    public void Add(uint id, SharedGroup sharedGroup)
    {
        Furniture.Add(id, sharedGroup);
        sharedGroup.Spawn();
    }
    
    public bool Remove(SharedGroup sharedGroup) => Remove(sharedGroup.Id, out _);
    public bool Remove(uint id, out SharedGroup? sharedGroup) => Furniture.Remove(id, out sharedGroup);

    public void Clear(bool disposing = false)
    {
        _cts.Cancel();
        _cts.Dispose();
        
        foreach (var furn in Furniture.Values)
        {
            try
            {
                furn.Dispose();
            }
            catch (Exception e)
            {
                Svc.Log.Error(e, "Error while disposing Shared Group");
            }
        } 
        
        Furniture.Clear();
        IsPreviewing = false;
        
        if (!disposing) _cts = new CancellationTokenSource();
    }

    public void Dispose()
    {
        Svc.ClientState.ZoneInit -= OnZoneInit;
        SaveWatcher.Changed -= OnFileSaved;
        
        SaveWatcher.Dispose();

        Svc.Framework.Run(() =>
        {
            if (!_furnitureShowing)
                ToggleRealFurniture(true);
            
            Clear(true);
        });
    }
}