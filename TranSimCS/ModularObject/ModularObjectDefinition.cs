using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace TranSimCS.ModularObject {
    public sealed class ModularObjectDefinition {
        public required string Id { get; init; }
        public required Type ObjectType { get; init; }

        public required ObjectFactory Factory { get; init; }

        public bool IsIPosition { get; init; }
        public bool IsIObjMesh { get; init; }
        public bool IsISimulation { get; init; }

        public required ObjectIndexDefinition Index { get; init; }
    }
}
