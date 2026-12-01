namespace _42.Platform.Exhibition.Director.Staging;

// What came back for a write: the status, the platform's ErrorCode, and its Message only for the 409 of a Refused
// step, which is the point of that step. When a schema refused the write, the first error of the schema follows the
// Message, in the platform's words: "... #/hr.survivalTracking.livesPerEmployee: NumberTooBig". A status of 0 says
// that no answer came; the code then says why (Timeout, Unreachable).
public sealed record WriteResponseView(int Status, string? Code, string? Message);
