using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TranSimCS.ModularObject {
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ModularObjectDefinitionAttribute : Attribute {
        public string Id { get; }

        public ModularObjectDefinitionAttribute(string id) {
            Id = id;
        }
    }
}
