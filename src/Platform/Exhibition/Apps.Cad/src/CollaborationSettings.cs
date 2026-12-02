namespace _42.Platform.Exhibition.Apps.Cad;

// cad.collaboration: how many people may edit one model at a time.
public sealed record CollaborationSettings(int? MaxEditors);
