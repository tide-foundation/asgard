using System.Text.Json.Serialization;
using Tide.Asgard.Core.mTLS;
using Tide.Asgard.Core.PolicyHelpers;

namespace Tide.Asgard.Core;

/// <summary>
/// The JSON Asgard reads from Tidecloak. The serializer for each type is generated at build, so reading them needs no
/// reflection - which an app published as native AOT does not have.
/// </summary>
[JsonSerializable(typeof(TidePolicyRepresentation))]
[JsonSerializable(typeof(List<TidePolicyRepresentation>))]
[JsonSerializable(typeof(AddPolicyResponse))]
[JsonSerializable(typeof(ResourceIdentityEnrollment.ResourceIdentityResponse))]
internal sealed partial class AsgardJsonContext : JsonSerializerContext;
