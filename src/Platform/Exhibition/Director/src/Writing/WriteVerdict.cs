namespace _42.Platform.Exhibition.Director.Writing;

// What one attempt of a write came to, by the status of the platform.
internal enum WriteVerdict
{
    // 2xx: the platform took the write.
    Accepted,

    // 409: the platform refused the value, as a schema does.
    Refused,

    // 401 or 403: the machine may not write. Nothing on the stage can be played or put back.
    Denied,

    // Any other answer that sending again does not change.
    Rejected,

    // A network error, a timeout, 408, 429 or 5xx: worth sending again. Every write is idempotent.
    Transient,
}
