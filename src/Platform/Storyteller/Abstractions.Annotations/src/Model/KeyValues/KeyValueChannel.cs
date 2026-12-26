using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// How a caller reached the API, for the audit; who gets secrets is decided by SecretDelivery, not by the channel.
[JsonConverter(typeof(StringEnumConverter))]
public enum KeyValueChannel
{
    User = 0,
    MachineMtls,
    MachineToken,
    System,
}
