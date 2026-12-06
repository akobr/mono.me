namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The ids of the other documents in the machines' partition "{project}.access" (Backend.CosmosDb): a certificate record
// of before 424-437 (mcert.{THUMBPRINT}), a shared certificate (scr.{thumbprint}) and an access audit record
// (aca.{yyyyMMddHHmmssfffffff}.{guid:N}). None of them is a machine id, so the routes of one machine refuse each with
// 400 after the caller's role check and before they read the machine (424-115).
public static class AccessPartitionDocumentIds
{
    public static TheoryData<string> All => new()
    {
        "mcert.3F2C6A8E6C1D4A599A470A2F4F4C1B2D0A1B2C3D",
        "scr.3F2C6A8E6C1D4A599A470A2F4F4C1B2D0A1B2C3D",
        "aca.202612060206501234567.3f2c6a8e6c1d4a599a470a2f4f4c1b2d",
    };
}
