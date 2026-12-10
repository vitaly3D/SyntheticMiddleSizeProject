using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Turns products into output.
    internal interface IWriter<out TOutput>
    {
        TOutput Write(IEnumerable<IDefinition> products);
    }
}
