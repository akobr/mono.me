namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSharedTests.Settings_DefaultTimeZone_NewAnnotationStartsInIt in SettingsSharedTests.json: the zone
// that the test makes the project's default, always at GMT+9 (no daylight saving time), the text it searches the zone by,
// and the subject it creates in the zone. The browser runs in Europe/Prague; a zone with another offset shows that the
// setting, not the browser, decides.
public sealed record DefaultTimeZoneModel(string TimeZone, string Search, string Annotation);
