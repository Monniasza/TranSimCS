using System;
using System.Collections.Generic;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Component managing terminal docking and cargo transfer operations for transport vehicles.
    /// </summary>
    public class FacilityTerminalComponent {
        public TerminalDockType DockType { get; set; } = TerminalDockType.Truck;
        
        private int _maxDockingSlots = 2;
        public int MaxDockingSlots {
            get => _maxDockingSlots;
            set => _maxDockingSlots = Math.Max(1, value);
        }

        public float TransferRate { get; set; } = 10f; // Units per second
        
        private readonly List<string> _dockedVehicles = new();
        public IReadOnlyList<string> DockedVehicles => _dockedVehicles.AsReadOnly();
        public int OccupiedSlots => _dockedVehicles.Count;
        public bool HasAvailableSlot => OccupiedSlots < MaxDockingSlots;

        public FacilityTerminalComponent() { }

        public FacilityTerminalComponent(TerminalDockType dockType, int maxSlots = 2, float transferRate = 10f) {
            DockType = dockType;
            MaxDockingSlots = maxSlots;
            TransferRate = transferRate;
        }

        /// <summary>
        /// Attempts to dock a vehicle at this terminal.
        /// </summary>
        public bool TryDockVehicle(string vehicleId) {
            if (string.IsNullOrWhiteSpace(vehicleId)) return false;
            if (!HasAvailableSlot) return false;
            if (_dockedVehicles.Contains(vehicleId)) return true;
            _dockedVehicles.Add(vehicleId);
            return true;
        }

        /// <summary>
        /// Undocks a vehicle from this terminal.
        /// </summary>
        public bool UndockVehicle(string vehicleId) {
            return _dockedVehicles.Remove(vehicleId);
        }

        /// <summary>
        /// Processes cargo transfer for a docked vehicle over deltaTime seconds.
        /// </summary>
        public float ProcessTransfer(FacilityStorageComponent storage, float deltaTime, bool isLoadingVehicle, float vehicleStorageAmount, float vehicleStorageCapacity) {
            if (_dockedVehicles.Count == 0 || storage == null || deltaTime <= 0f) return 0f;
            
            float potentialTransfer = TransferRate * deltaTime * _dockedVehicles.Count;

            if (isLoadingVehicle) {
                // Withdraw from facility storage and load into vehicle
                float availableVehicleSpace = MathF.Max(0f, vehicleStorageCapacity - vehicleStorageAmount);
                float maxTransfer = MathF.Min(potentialTransfer, availableVehicleSpace);
                float actualWithdrawn = storage.Withdraw(maxTransfer);
                return actualWithdrawn;
            } else {
                // Unload from vehicle into facility storage
                float maxTransfer = MathF.Min(potentialTransfer, vehicleStorageAmount);
                float actualDeposited = storage.Deposit(maxTransfer);
                return actualDeposited;
            }
        }
    }
}
