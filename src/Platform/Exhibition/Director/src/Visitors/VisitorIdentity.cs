using System.Security.Cryptography;
using System.Text;

namespace _42.Platform.Exhibition.Director.Visitors;

// Who a visitor is to the Director: a hash of the subject, keyed with a salt that is made at the start and lives in
// the memory of this process only. It tells two visitors apart for the limits and for the restore of a run, and says
// nothing about the person: neither the subject nor the token is kept.
internal sealed class VisitorIdentity
{
    // The one visitor of the open mode.
    private const string OpenVisitor = "open";

    private readonly byte[] _salt = RandomNumberGenerator.GetBytes(32);

    public string Open => Of(OpenVisitor);

    public string Of(string subject)
    {
        return Convert.ToHexString(HMACSHA256.HashData(_salt, Encoding.UTF8.GetBytes(subject)));
    }
}
