using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using TranSimCS.Facilities;
using TranSimCS.Geometry;
using TranSimCS.Mode;
using TranSimCS.Snapping;
using TranSimCS.Worlds;
using TranSimCS.Worlds.Building;
using Xunit;

namespace TranSimCSTests {
    public class FacilityTests {

        [Fact]
        public void TestFacilityModuleCreationAndDefaults() {
            var warehouse = new FacilityModule(FacilityModuleType.StorageWarehouse);
            Assert.Equal(FacilityModuleType.StorageWarehouse, warehouse.ModuleType);
            Assert.NotNull(warehouse.Storage);
            Assert.Null(warehouse.Terminal);
            Assert.Equal(1000f, warehouse.Storage!.Capacity);
            Assert.Equal(FacilityResourceType.GeneralCargo, warehouse.Storage.PrimaryResource);
            Assert.NotEmpty(warehouse.Sockets);

            var truckTerminal = new FacilityModule(FacilityModuleType.TruckTerminal);
            Assert.Equal(FacilityModuleType.TruckTerminal, truckTerminal.ModuleType);
            Assert.NotNull(truckTerminal.Storage);
            Assert.NotNull(truckTerminal.Terminal);
            Assert.Equal(TerminalDockType.Truck, truckTerminal.Terminal!.DockType);
            Assert.Equal(3, truckTerminal.Terminal.MaxDockingSlots);
        }

        [Fact]
        public void TestFacilityStorageComponent() {
            var storage = new FacilityStorageComponent(FacilityResourceType.Fluids, 500f, 100f);
            Assert.Equal(500f, storage.Capacity);
            Assert.Equal(100f, storage.CurrentAmount);
            Assert.Equal(400f, storage.AvailableSpace);
            Assert.Equal(20f, storage.FillPercentage);

            float deposited = storage.Deposit(250f);
            Assert.Equal(250f, deposited);
            Assert.Equal(350f, storage.CurrentAmount);

            // Deposit overflow check
            float overflowDeposit = storage.Deposit(300f);
            Assert.Equal(150f, overflowDeposit);
            Assert.Equal(500f, storage.CurrentAmount);
            Assert.True(storage.IsFull);

            float withdrawn = storage.Withdraw(200f);
            Assert.Equal(200f, withdrawn);
            Assert.Equal(300f, storage.CurrentAmount);

            storage.Clear();
            Assert.True(storage.IsEmpty);
            Assert.Equal(0f, storage.CurrentAmount);
        }

        [Fact]
        public void TestFacilityTerminalComponent() {
            var terminal = new FacilityTerminalComponent(TerminalDockType.Truck, 2, 10f);
            Assert.True(terminal.HasAvailableSlot);
            Assert.Equal(0, terminal.OccupiedSlots);

            Assert.True(terminal.TryDockVehicle("Truck-1"));
            Assert.True(terminal.TryDockVehicle("Truck-2"));
            Assert.Equal(2, terminal.OccupiedSlots);
            Assert.False(terminal.HasAvailableSlot);

            // Exceed capacity
            Assert.False(terminal.TryDockVehicle("Truck-3"));

            // Cargo transfer simulation
            var storage = new FacilityStorageComponent(FacilityResourceType.GeneralCargo, 200f, 0f);
            float actualTransferred = terminal.ProcessTransfer(storage, 2.0f, isLoadingVehicle: false, vehicleStorageAmount: 50f, vehicleStorageCapacity: 100f);
            
            // TransferRate = 10 * 2s * 2 trucks = 40 units
            Assert.Equal(40f, actualTransferred);
            Assert.Equal(40f, storage.CurrentAmount);

            Assert.True(terminal.UndockVehicle("Truck-1"));
            Assert.Equal(1, terminal.OccupiedSlots);
        }

        [Fact]
        public void TestModularFacilityAggregation() {
            Guid facilityId = Guid.NewGuid();
            var facility = new ModularFacility(facilityId, "Test Logistics Depot");

            var mod1 = new FacilityModule(FacilityModuleType.StorageWarehouse);
            mod1.Storage!.Capacity = 1000f;
            mod1.Storage.CurrentAmount = 200f;

            var mod2 = new FacilityModule(FacilityModuleType.StorageWarehouse);
            mod2.Storage!.Capacity = 500f;
            mod2.Storage.CurrentAmount = 100f;

            facility.AddModule(mod1);
            facility.AddModule(mod2);

            Assert.Equal(facilityId, mod1.FacilityId);
            Assert.Equal(facilityId, mod2.FacilityId);
            Assert.Equal(1500f, facility.GetTotalStorageCapacity(FacilityResourceType.GeneralCargo));
            Assert.Equal(300f, facility.GetTotalStoredAmount(FacilityResourceType.GeneralCargo));
            Assert.Equal(1200f, facility.GetTotalAvailableSpace(FacilityResourceType.GeneralCargo));

            // Deposit to facility
            float deposited = facility.DepositToFacility(FacilityResourceType.GeneralCargo, 500f);
            Assert.Equal(500f, deposited);
            Assert.Equal(800f, facility.GetTotalStoredAmount(FacilityResourceType.GeneralCargo));

            // Withdraw from facility
            float withdrawn = facility.WithdrawFromFacility(FacilityResourceType.GeneralCargo, 400f);
            Assert.Equal(400f, withdrawn);
            Assert.Equal(400f, facility.GetTotalStoredAmount(FacilityResourceType.GeneralCargo));
        }

        [Fact]
        public void TestFacilityGraphConnectivity() {
            var facility = new ModularFacility(Guid.NewGuid());
            var modA = new FacilityModule(FacilityModuleType.Hub);
            var modB = new FacilityModule(FacilityModuleType.StorageWarehouse);
            var modC = new FacilityModule(FacilityModuleType.TruckTerminal);

            facility.AddModule(modA);
            facility.AddModule(modB);
            facility.AddModule(modC);

            // Initially unconnected
            Assert.False(facility.IsConnectedGraph());

            // Connect A <-> B and B <-> C
            modA.ConnectedModuleIds.Add(modB.Guid);
            modB.ConnectedModuleIds.Add(modA.Guid);

            modB.ConnectedModuleIds.Add(modC.Guid);
            modC.ConnectedModuleIds.Add(modB.Guid);

            Assert.True(facility.IsConnectedGraph());
        }

        [Fact]
        public void TestFacilitySnapping() {
            var world = new TSWorld();
            var existingMod = new FacilityModule(FacilityModuleType.Hub);
            existingMod.PositionProp.Value = new PositionEulerAngles(Vector3.Zero, 0);
            world.Buildings.data.Add(existingMod);

            var candidateMod = new FacilityModule(FacilityModuleType.StorageWarehouse);
            var rawPos = new PositionEulerAngles(new Vector3(5f, 0f, 0f), 0);

            var grid = new SnappingGrid();

            SnapResult result = FacilitySnapping.FindBestSnap(
                world,
                candidateMod,
                rawPos,
                grid,
                socketSnapThreshold: 15.0f,
                allowSocketSnap: true,
                allowGridSnap: true
            );

            Assert.True(result.IsSnapped);
            Assert.Equal("Socket", result.SnapType);
            Assert.Equal(existingMod, result.SnappedToModule);
            Assert.NotNull(result.TargetSocket);
            Assert.NotNull(result.CandidateSocket);
        }

        [Fact]
        public void TestDifferentSizedModuleCommonFloorSnapping() {
            var world = new TSWorld();
            
            // Existing tall module (height = 10)
            var tallMod = new FacilityModule(FacilityModuleType.Hub, new Vector3i(8, 10, 8));
            tallMod.PositionProp.Value = new PositionEulerAngles(Vector3.Zero, 0);
            world.Buildings.data.Add(tallMod);

            // Candidate short module (height = 2)
            var shortMod = new FacilityModule(FacilityModuleType.StorageWarehouse, new Vector3i(8, 2, 8));
            var rawPos = new PositionEulerAngles(new Vector3(5f, 0f, 0f), 0);

            SnapResult result = FacilitySnapping.FindBestSnap(
                world,
                shortMod,
                rawPos,
                null,
                socketSnapThreshold: 15.0f,
                allowSocketSnap: true,
                allowGridSnap: false
            );

            Assert.True(result.IsSnapped);
            // Verify both modules snap to common floor Y = 0
            Assert.Equal(0f, result.TargetPosition.Position.Y);
        }

        [Fact]
        public void TestFacilityModuleSerialization() {
            var world = new TSWorld();
            var module = new FacilityModule(FacilityModuleType.TruckTerminal);
            module.PositionProp.Value = new PositionEulerAngles(new Vector3(10f, 0f, 20f), 100);
            module.Storage!.CurrentAmount = 150f;
            world.Buildings.data.Add(module);

            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream);
            world.Buildings.SaveToJson(writer, new JsonSerializerOptions());
            writer.Flush();

            string json = Encoding.UTF8.GetString(stream.ToArray());
            Assert.Contains("moduleType", json);
            Assert.Contains("facilityId", json);

            var newWorld = new TSWorld();
            var reader = new Utf8JsonReader(stream.ToArray());
            newWorld.Buildings.ReadFromJson(ref reader, new JsonSerializerOptions());

            Assert.Single(newWorld.Buildings.data);
            var loadedObj = newWorld.Buildings.data.First();
            Assert.IsType<FacilityModule>(loadedObj);
            
            var loadedModule = (FacilityModule)loadedObj;
            Assert.Equal(FacilityModuleType.TruckTerminal, loadedModule.ModuleType);
            Assert.Equal(10f, loadedModule.PositionProp.Value.Position.X);
            Assert.Equal(150f, loadedModule.Storage!.CurrentAmount);
        }

        [Fact]
        public void TestVerticalLineDrawSafety() {
            var mesh = new TranSimCS.Model.Mesh();
            Vector3 start = new Vector3(0, 0, 0);
            Vector3 end = new Vector3(0, 6f, 0);
            
            // DrawLine with normal parallel to direction (UnitY)
            TranSimCS.Model.RenderUtil.DrawLine(mesh, start, end, Vector3.UnitY, TranSimCS.Colors.White, 0.4f);

            Assert.NotEmpty(mesh.Vertices);
            foreach (var v in mesh.Vertices) {
                Assert.True(float.IsFinite(v.Position.X));
                Assert.True(float.IsFinite(v.Position.Y));
                Assert.True(float.IsFinite(v.Position.Z));
            }
        }
    }
}
