using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using TranSimCS.Geometry;
using TranSimCS.Model;
using TranSimCS.Property;
using TranSimCS.SceneGraph;
using TranSimCS.SilkNet;
using TranSimCS.Worlds;
using TranSimCS.Worlds.Building;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Represents a building module in the modular facility system.
    /// Supports storage, terminal docking, attachment sockets, and custom 3D rendering.
    /// </summary>
    public class FacilityModule : BuildingUnit {
        public FacilityModuleType ModuleType { get; set; } = FacilityModuleType.Hub;
        public Guid FacilityId { get; set; } = Guid.NewGuid();

        public FacilityStorageComponent? Storage { get; set; }
        public FacilityTerminalComponent? Terminal { get; set; }

        public List<FacilitySocket> Sockets { get; } = new();
        public List<Guid> ConnectedModuleIds { get; } = new();

        public FacilityModule() : base() {
            RegisterSizeListener();
            ConfigureModuleDefaults(FacilityModuleType.Hub);
        }

        public FacilityModule(FacilityModuleType type, Vector3i? size = null) : base() {
            RegisterSizeListener();
            ConfigureModuleDefaults(type, size);
        }

        private void RegisterSizeListener() {
            UnitSizeProp.ValueChanged += (sender, old, value) => {
                GenerateDefaultSockets();
                Mesh.Invalidate();
            };
        }

        public void ConfigureModuleDefaults(FacilityModuleType type, Vector3i? size = null) {
            ModuleType = type;
            
            switch (type) {
                case FacilityModuleType.Hub:
                    UnitSizeProp.Value = size ?? new Vector3i(8, 4, 8);
                    Storage = new FacilityStorageComponent(FacilityResourceType.GeneralCargo, 500f, 100f);
                    Terminal = null;
                    break;
                case FacilityModuleType.StorageWarehouse:
                    UnitSizeProp.Value = size ?? new Vector3i(10, 3, 6);
                    Storage = new FacilityStorageComponent(FacilityResourceType.GeneralCargo, 1000f, 250f);
                    Terminal = null;
                    break;
                case FacilityModuleType.FluidStorage:
                    UnitSizeProp.Value = size ?? new Vector3i(6, 5, 6);
                    Storage = new FacilityStorageComponent(FacilityResourceType.Fluids, 2000f, 500f);
                    Terminal = null;
                    break;
                case FacilityModuleType.TruckTerminal:
                    UnitSizeProp.Value = size ?? new Vector3i(12, 2, 6);
                    Storage = new FacilityStorageComponent(FacilityResourceType.GeneralCargo, 300f, 0f);
                    Terminal = new FacilityTerminalComponent(TerminalDockType.Truck, 3, 20f);
                    break;
                case FacilityModuleType.FreightRailTerminal:
                    UnitSizeProp.Value = size ?? new Vector3i(16, 2, 4);
                    Storage = new FacilityStorageComponent(FacilityResourceType.Containers, 600f, 0f);
                    Terminal = new FacilityTerminalComponent(TerminalDockType.Rail, 2, 35f);
                    break;
                case FacilityModuleType.PassengerTerminal:
                    UnitSizeProp.Value = size ?? new Vector3i(10, 3, 6);
                    Storage = new FacilityStorageComponent(FacilityResourceType.Passengers, 400f, 50f);
                    Terminal = new FacilityTerminalComponent(TerminalDockType.Bus, 4, 15f);
                    break;
                case FacilityModuleType.Connector:
                    UnitSizeProp.Value = size ?? new Vector3i(4, 2, 4);
                    Storage = null;
                    Terminal = null;
                    break;
                case FacilityModuleType.ProcessingPlant:
                    UnitSizeProp.Value = size ?? new Vector3i(8, 4, 8);
                    Storage = new FacilityStorageComponent(FacilityResourceType.RawMaterials, 800f, 200f);
                    Terminal = null;
                    break;
            }

            if (Storage != null) {
                Storage.Capacity *= UnitSizeProp.Value.Volume(); // Scale storage capacity based on module volume
            }
            if (Terminal != null) {
                // Scale docking slots and loading rate based on module perimeter (width + depth) to allow more docks for larger modules
                var mul = UnitSizeProp.Value.x + UnitSizeProp.Value.z;
                Terminal.MaxDockingSlots *= mul;
                Terminal.TransferRate *= mul;
            }
            

            GenerateDefaultSockets();
            Mesh.Invalidate();
        }

        /// <summary>
        /// Generates standard attachment sockets along module boundaries at floor level.
        /// </summary>
        public void GenerateDefaultSockets() {
            Sockets.Clear();
            var size = UnitSizeProp.Value;
            float w = size.x * 2.0f; // Half width in meters (size.x * 4 / 2)
            float d = size.z * 2.0f; // Half depth in meters (size.z * 4 / 2)
            float h = 0f;            // Floor level in meters (common ground plane)

            Vector3 offset = new(w, 0, d); // Offset for socket placement

            // Sockets on 4 sides (N, S, E, W) aligned to common floor level
            Sockets.Add(new FacilitySocket("North", offset + new Vector3(w, h, 0), Vector3.UnitX, "Standard"));
            Sockets.Add(new FacilitySocket("South", offset + new Vector3(-w, h, 0), -Vector3.UnitX, "Standard"));
            Sockets.Add(new FacilitySocket("East",  offset + new Vector3(0, h, d), Vector3.UnitZ, "Standard"));
            Sockets.Add(new FacilitySocket("West",  offset + new Vector3(0, h, -d), -Vector3.UnitZ, "Standard"));

            if (ModuleType == FacilityModuleType.TruckTerminal || ModuleType == FacilityModuleType.FreightRailTerminal) {
                Sockets.Add(new FacilitySocket("DockBay1", offset + new Vector3(0, 0f, d), Vector3.UnitZ, "Dock"));
                Sockets.Add(new FacilitySocket("DockBay2", offset + new Vector3(0, 0f, -d), -Vector3.UnitZ, "Dock"));
            }
        }

        public new void Demolish() {
            // Disconnect from connected sockets
            foreach (var socket in Sockets) {
                socket.ConnectedModuleId = null;
                socket.ConnectedSocketId = null;
            }
            ConnectedModuleIds.Clear();
            base.Demolish();
        }
    }
}
