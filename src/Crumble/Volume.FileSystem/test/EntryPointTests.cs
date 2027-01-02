using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.FileSystem.UnitTests;

public class EntryPointTests
{
    private static readonly string Folder = new MockFileSystem().Path.GetFullPath("/data/scans");

    [Fact]
    public async Task A_crumb_gets_a_client_for_the_volume_of_its_event()
    {
        var files = new MockFileSystem();
        files.AddFile(files.Path.Join(Folder, "a.txt"), new MockFileData("a"));
        files.AddDirectory(files.Path.GetFullPath("/data/other"));
        await using var services = CreateServices(files)
            .AddFileVolume("scans", Folder)
            .AddFileVolume("default", files.Path.GetFullPath("/data/other"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var context = new OrleansCrumbExecutionContext();
        var factory = services.GetRequiredService<IVolumeClientFactory>();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
        (await factory.CreateClient(context).GetContent("a.txt", TestContext.Current.CancellationToken)).ShouldBeNull();
        context.Properties[VolumeKeys.PropertyName] = "scans";
        (await factory.CreateClient(context).GetContent("a.txt", TestContext.Current.CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public void The_file_system_is_the_real_one_by_default()
    {
        using var services = CreateServices().AddFileVolume("scans", Folder).BuildServiceProvider();

        services.GetRequiredService<IFileSystem>().ShouldBeOfType<System.IO.Abstractions.FileSystem>();
    }

    [Fact]
    public void A_volume_in_another_store_needs_no_folder()
    {
        using var services = CreateServices()
            .AddFileVolume("scans", Folder)
            .Configure<VolumeMap>(static map => map.Add(new VolumeRegistration("archive", "another store")))
            .BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    /// <summary>A volume must not depend on the current directory, and Windows does not resolve the names of a device path.</summary>
    [Theory]
    [InlineData("scans")]
    [InlineData("./scans")]
    [InlineData(@"\\?\C:\scans")]
    [InlineData(@"\\.\C:\scans")]
    [InlineData(@"\??\C:\scans")]
    public void A_folder_without_its_full_path_stops_the_start_of_the_host(string folder)
    {
        using var services = CreateServices().AddFileVolume("fine", Folder).AddFileVolume("scans", folder).BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate())
            .Failures.ShouldHaveSingleItem().ShouldStartWith($"The folder '{folder}' of the volume 'scans' must be a full path");
    }

    /// <summary>Windows also takes a slash for a backslash. On Linux this is the usual path of a folder with a strange name.</summary>
    [Fact]
    public void A_device_path_with_slashes_stops_the_start_of_the_host_on_Windows()
    {
        using var services = CreateServices().AddFileVolume("scans", "//?/C:/scans").BuildServiceProvider();
        var validate = () => services.GetRequiredService<IStartupValidator>().Validate();

        if (OperatingSystem.IsWindows())
        {
            Should.Throw<OptionsValidationException>(validate);
        }
        else
        {
            Should.NotThrow(validate);
        }
    }

    [Fact]
    public void A_volume_with_two_folders_stops_the_start_of_the_host()
    {
        using var services = CreateServices()
            .AddFileVolume("scans", Folder)
            .AddFileVolume("scans", Folder)
            .AddFileVolume("scans", Folder + "2")
            .BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate())
            .Failures.ShouldHaveSingleItem().ShouldStartWith($"The volume 'scans' is in more than one place: file system ({Folder}) and file system ({Folder}2).");
    }

    [Theory]
    [InlineData("in/")]
    [InlineData("nul")]
    [InlineData("a:b")]
    public void A_context_with_a_refused_folder_has_no_client(string rootPath)
    {
        using var services = CreateServices(new MockFileSystem()).AddFileVolume("scans", Folder).BuildServiceProvider();

        Should.Throw<ArgumentException>(() => services.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext(), new VolumeContext("scans", rootPath)));
    }

    [Fact]
    public void A_volume_needs_a_key_and_a_folder()
    {
        Should.Throw<ArgumentException>(() => new ServiceCollection().AddFileVolume(string.Empty, Folder));
        Should.Throw<ArgumentException>(() => new ServiceCollection().AddFileVolume("scans", string.Empty));
    }

    private static IServiceCollection CreateServices(IFileSystem? files = null)
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        return files is null ? services : services.AddSingleton(files);
    }

    private sealed record VolumeContext(string? VolumeKey, string? RootPath) : IVolumeContext;
}
