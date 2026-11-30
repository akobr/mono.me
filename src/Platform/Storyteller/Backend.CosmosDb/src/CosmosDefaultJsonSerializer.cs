using System;
using System.IO;
using System.Text;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace _42.Platform.Storyteller;

/// <summary>
/// <para>
/// A Cosmos DB serializer on JSON.NET with settings of its own.
/// </para>
/// <para>
/// Adapted from <c>CosmosJsonDotNetSerializer</c> of the Azure Cosmos DB .NET SDK
/// (https://github.com/Azure/azure-cosmos-dotnet-v3, <c>Microsoft.Azure.Cosmos/src/Serializer/CosmosJsonDotNetSerializer.cs</c>),
/// Copyright (c) Microsoft Corporation, under the MIT License (the full text is in THIRD-PARTY-NOTICES.md at the root of the repository).
/// Changed here: the name, a public class, and no binary encoding.
/// </para>
/// </summary>
public class CosmosDefaultJsonSerializer : CosmosSerializer
{
    private static readonly Encoding DefaultEncoding = new UTF8Encoding(false, true);
    private readonly JsonSerializerSettings _serializerSettings;

    /// <summary>
    /// Create a serializer that uses the JSON.net serializer
    /// </summary>
    /// <remarks>
    /// This is internal to reduce exposure of JSON.net types so
    /// it is easier to convert to System.Text.Json
    /// </remarks>
    internal CosmosDefaultJsonSerializer()
    {
        this._serializerSettings = new();
    }

    /// <summary>
    /// Create a serializer that uses the JSON.net serializer
    /// </summary>
    /// <remarks>
    /// This is internal to reduce exposure of JSON.net types so
    /// it is easier to convert to System.Text.Json
    /// </remarks>
    internal CosmosDefaultJsonSerializer(CosmosSerializationOptions? cosmosSerializerOptions)
    {
        if (cosmosSerializerOptions == null)
        {
            this._serializerSettings = new();
            return;
        }

        var jsonSerializerSettings = new JsonSerializerSettings
        {
            NullValueHandling = cosmosSerializerOptions.IgnoreNullValues ? NullValueHandling.Ignore : NullValueHandling.Include,
            Formatting = cosmosSerializerOptions.Indented ? Formatting.Indented : Formatting.None,
            ContractResolver = cosmosSerializerOptions.PropertyNamingPolicy == CosmosPropertyNamingPolicy.CamelCase
                ? new CamelCasePropertyNamesContractResolver()
                : null,
            MaxDepth = 64, // https://github.com/advisories/GHSA-5crp-9r3c-p9vr
        };

        this._serializerSettings = jsonSerializerSettings;
    }

    /// <summary>
    /// Create a serializer that uses the JSON.net serializer
    /// </summary>
    /// <remarks>
    /// This is internal to reduce exposure of JSON.net types so
    /// it is easier to convert to System.Text.Json
    /// </remarks>
    internal CosmosDefaultJsonSerializer(JsonSerializerSettings jsonSerializerSettings)
    {
        this._serializerSettings = jsonSerializerSettings ?? throw new ArgumentNullException(nameof(jsonSerializerSettings));
    }

    /// <summary>
    /// Convert a Stream to the passed in type.
    /// </summary>
    /// <typeparam name="T">The type of object that should be deserialized</typeparam>
    /// <param name="stream">An open stream that is readable that contains JSON</param>
    /// <returns>The object representing the deserialized stream</returns>
    public override T FromStream<T>(Stream stream)
    {
        using (stream)
        {
            if (typeof(Stream).IsAssignableFrom(typeof(T)))
            {
                return (T)(object)stream;
            }

            using (var sr = new StreamReader(stream))
            {
                using (var jsonTextReader = new JsonTextReader(sr))
                {
                    var jsonSerializer = this.GetSerializer();
                    return jsonSerializer.Deserialize<T>(jsonTextReader);
                }
            }
        }
    }

    /// <summary>
    /// Converts an object to a open readable stream
    /// </summary>
    /// <typeparam name="T">The type of object being serialized</typeparam>
    /// <param name="input">The object to be serialized</param>
    /// <returns>An open readable stream containing the JSON of the serialized object</returns>
    public override Stream ToStream<T>(T input)
    {
        var streamPayload = new MemoryStream();
        using (var streamWriter = new StreamWriter(streamPayload, encoding: CosmosDefaultJsonSerializer.DefaultEncoding, bufferSize: 1024, leaveOpen: true))
        {
            using (JsonWriter writer = new JsonTextWriter(streamWriter))
            {
                writer.Formatting = Newtonsoft.Json.Formatting.None;
                var jsonSerializer = this.GetSerializer();
                jsonSerializer.Serialize(writer, input);
                writer.Flush();
                streamWriter.Flush();
            }
        }

        streamPayload.Position = 0;
        return streamPayload;
    }

    /// <summary>
    /// JsonSerializer has hit a race conditions with custom settings that cause null reference exception.
    /// To avoid the race condition a new JsonSerializer is created for each call
    /// </summary>
    private JsonSerializer GetSerializer()
    {
        return JsonSerializer.Create(this._serializerSettings);
    }
}
