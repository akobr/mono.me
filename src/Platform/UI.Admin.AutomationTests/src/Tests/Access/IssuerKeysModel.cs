namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of FederationTests.TrustedIssuers_KeySources_RequireJwks in FederationTests.json: the name and the address of a
// Custom issuer; an http JWKS URI, which the API refuses; the size in bits of the RSA key in the JSON Web Key Set that the
// test generates and pastes; and the https JWKS URI that the issuer's edit saves instead of it.
public sealed record IssuerKeysModel(string Name, string Issuer, string HttpJwksUri, int KeyBits, string JwksUri);
