#nullable enable

using System.Collections.Generic;
using System.Linq;

namespace Hardwired.Objects.Electrical
{
    public interface IHardwiredElectricalComponentHost
    {
        public virtual IEnumerable<ElectricalComponent> GetHostedComponents()
        {
            return Enumerable.Empty<ElectricalComponent>();
        }
    }
}
