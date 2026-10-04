using System;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Component managing resource storage inventory and capacity limits for a facility module.
    /// </summary>
    public class FacilityStorageComponent {
        public FacilityResourceType PrimaryResource { get; set; } = FacilityResourceType.GeneralCargo;
        
        private float _capacity;
        public float Capacity {
            get => _capacity;
            set => _capacity = MathF.Max(0f, value);
        }

        private float _currentAmount;
        public float CurrentAmount {
            get => _currentAmount;
            set => _currentAmount = MathF.Max(0f, MathF.Min(value, Capacity));
        }

        public float AvailableSpace => MathF.Max(0f, Capacity - CurrentAmount);
        public float FillPercentage => Capacity > 0f ? (CurrentAmount / Capacity) * 100f : 0f;
        public bool IsFull => CurrentAmount >= Capacity - 0.001f;
        public bool IsEmpty => CurrentAmount <= 0.001f;

        public FacilityStorageComponent() { }

        public FacilityStorageComponent(FacilityResourceType resourceType, float capacity, float initialAmount = 0f) {
            PrimaryResource = resourceType;
            Capacity = capacity;
            CurrentAmount = initialAmount;
        }

        /// <summary>
        /// Deposits an amount of resource into storage up to available capacity.
        /// Returns the actual amount deposited.
        /// </summary>
        public float Deposit(float amount) {
            if (amount <= 0f) return 0f;
            float space = AvailableSpace;
            float toAdd = MathF.Min(amount, space);
            CurrentAmount += toAdd;
            return toAdd;
        }

        /// <summary>
        /// Withdraws an amount of resource from storage up to available amount.
        /// Returns the actual amount withdrawn.
        /// </summary>
        public float Withdraw(float amount) {
            if (amount <= 0f) return 0f;
            float toRemove = MathF.Min(amount, CurrentAmount);
            CurrentAmount -= toRemove;
            return toRemove;
        }

        /// <summary>
        /// Clears all stored items.
        /// </summary>
        public void Clear() {
            CurrentAmount = 0f;
        }
    }
}
