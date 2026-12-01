using Aspire.Hosting.JavaScript;

namespace _42.Platform.Exhibition.Aspire.Host;

// Prepares the SPA before its Vite dev server starts, as the platform's host prepares the admin UI: exhibition-ui-sdk
// installs and builds the TypeScript SDK, then the built-in exhibition-ui-installer installs the SPA's packages. Both
// run the prepare:local script of their folder, which skips what is up to date.
//
// The SPA's script only says that the SDK is not built. The SDK step is here so that this host also starts on a clean
// clone and against a platform that runs elsewhere. After the platform's host, which runs the same step for the admin
// UI, it finds everything done. The two hosts share the SDK's folder, so they must not prepare it at the same moment.
internal static class ExhibitionUiPreparation
{
    private const string SdkResourceName = "exhibition-ui-sdk";

    public static IResourceBuilder<ViteAppResource> WithLocalPreparation(this IResourceBuilder<ViteAppResource> ui, string sdkDirectory)
    {
        var builder = ui.ApplicationBuilder;

        if (!builder.ExecutionContext.IsRunMode)
        {
            return ui;
        }

        var sdk = builder
            .AddExecutable(SdkResourceName, "node", sdkDirectory, "scripts/prepare-local.mjs")
            .WithParentRelationship(ui)
            .ExcludeFromManifest();

        // AddViteApp has already created exhibition-ui-installer, and the SPA waits for it to complete. A second
        // WithNpm keeps that installer and only replaces its arguments, which it reads from the last annotation at start.
        ui.WithNpm(install: true, installCommand: "run", installArgs: ["prepare:local"]);
        var installer = ui.Resource.Annotations.OfType<JavaScriptPackageInstallerAnnotation>().Last().Resource;
        builder.CreateResourceBuilder(installer).WaitForCompletion(sdk);

        return ui;
    }
}
