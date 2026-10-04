using System;
using System.Collections.Generic;
using System.Linq;
using TranSimCS.Worlds;

namespace TranSimCS.Facilities {
    /// <summary>
    /// Logical aggregation of interconnected facility modules forming a complete facility compound.
    /// Manages network-wide storage distribution, transport throughput, and graph connectivity.
    /// </summary>
    public class ModularFacility {
        public Guid FacilityId { get; }
        public string Name { get; set; }

        public List<FacilityModule> Modules { get; } = new();

        public ModularFacility(Guid facilityId, string? name = null) {
            FacilityId = facilityId;
            Name = name ?? $"Facility-{facilityId.ToString()[..6]}";
        }

        public void AddModule(FacilityModule module) {
            ArgumentNullException.ThrowIfNull(module, nameof(module));
            module.FacilityId = FacilityId;
            if (!Modules.Contains(module)) {
                Modules.Add(module);
            }
        }

        public void RemoveModule(FacilityModule module) {
            Modules.Remove(module);
        }

        #region Storage Aggregation & Operations

        public float GetTotalStorageCapacity(FacilityResourceType resourceType) {
            return Modules
                .Where(m => m.Storage != null && m.Storage.PrimaryResource == resourceType)
                .Sum(m => m.Storage!.Capacity);
        }

        public float GetTotalStoredAmount(FacilityResourceType resourceType) {
            return Modules
                .Where(m => m.Storage != null && m.Storage.PrimaryResource == resourceType)
                .Sum(m => m.Storage!.CurrentAmount);
        }

        public float GetTotalAvailableSpace(FacilityResourceType resourceType) {
            return Modules
                .Where(m => m.Storage != null && m.Storage.PrimaryResource == resourceType)
                .Sum(m => m.Storage!.AvailableSpace);
        }

        /// <summary>
        /// Deposits an amount of resource into available storage modules across the facility.
        /// Returns total amount successfully deposited.
        /// </summary>
        public float DepositToFacility(FacilityResourceType resourceType, float amount) {
            if (amount <= 0f) return 0f;
            float remaining = amount;

            var storageModules = Modules
                .Where(m => m.Storage != null && m.Storage.PrimaryResource == resourceType && !m.Storage.IsFull)
                .OrderByDescending(m => m.Storage!.AvailableSpace);

            foreach (var module in storageModules) {
                float deposited = module.Storage!.Deposit(remaining);
                remaining -= deposited;
                if (remaining <= 0.001f) break;
            }

            return amount - remaining;
        }

        /// <summary>
        /// Withdraws an amount of resource from storage modules across the facility.
        /// Returns total amount successfully withdrawn.
        /// </summary>
        public float WithdrawFromFacility(FacilityResourceType resourceType, float amount) {
            if (amount <= 0f) return 0f;
            float remaining = amount;

            var storageModules = Modules
                .Where(m => m.Storage != null && m.Storage.PrimaryResource == resourceType && !m.Storage.IsEmpty)
                .OrderByDescending(m => m.Storage!.CurrentAmount);

            foreach (var module in storageModules) {
                float withdrawn = module.Storage!.Withdraw(remaining);
                remaining -= withdrawn;
                if (remaining <= 0.001f) break;
            }

            return amount - remaining;
        }

        #endregion

        #region Terminal & Dock Statistics

        public int TotalTerminals => Modules.Count(m => m.Terminal != null);

        public int TotalOccupiedDocks => Modules
            .Where(m => m.Terminal != null)
            .Sum(m => m.Terminal!.OccupiedSlots);

        public int TotalMaxDocks => Modules
            .Where(m => m.Terminal != null)
            .Sum(m => m.Terminal!.MaxDockingSlots);

        public float TotalTransferRate => Modules
            .Where(m => m.Terminal != null)
            .Sum(m => m.Terminal!.TransferRate);

        #endregion

        #region Graph Connectivity

        /// <summary>
        /// Returns true if all modules in this facility are connected together in a single graph component.
        /// </summary>
        public bool IsConnectedGraph() {
            if (Modules.Count <= 1) return true;

            var visited = new HashSet<Guid>();
            var queue = new Queue<FacilityModule>();

            queue.Enqueue(Modules[0]);
            visited.Add(Modules[0].Guid);

            var moduleDict = Modules.ToDictionary(m => m.Guid);

            while (queue.Count > 0) {
                var current = queue.Dequeue();

                // Find neighbor module IDs via socket connections or explicit links
                var neighborIds = current.ConnectedModuleIds
                    .Concat(current.Sockets.Where(s => s.ConnectedModuleId.HasValue).Select(s => s.ConnectedModuleId!.Value))
                    .Distinct();

                foreach (var nId in neighborIds) {
                    if (moduleDict.TryGetValue(nId, out var neighbor) && !visited.Contains(nId)) {
                        visited.Add(nId);
                        queue.Enqueue(neighbor);
                    }
                }
            }

            return visited.Count == Modules.Count;
        }

        #endregion

        #region World Integration Helpers

        /// <summary>
        /// Groups all facility modules in a TSWorld into ModularFacility objects.
        /// </summary>
        public static List<ModularFacility> GetFacilitiesInWorld(TSWorld world) {
            if (world == null) return new List<ModularFacility>();

            var facilityDict = new Dictionary<Guid, ModularFacility>();

            foreach (var building in world.Buildings.data) {
                if (building is FacilityModule module) {
                    if (!facilityDict.TryGetValue(module.FacilityId, out var facility)) {
                        facility = new ModularFacility(module.FacilityId);
                        facilityDict[module.FacilityId] = facility;
                    }
                    facility.AddModule(module);
                }
            }

            return facilityDict.Values.ToList();
        }

        #endregion
    }
}
