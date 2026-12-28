# Install

Here is the shortest way to get your hands dirty and use the tools.

## The .net mono repository

To install the mono-repo CLI, you need to have the dotnet ready on your machine and then run a single command:

``` powershell
dotnet tool install 42.Monorepo.Cli --global --prerelease
```

After that, you can use your favorite IDE and Git tools to build your first .net friendly mono repository. Creating it is as easy as running a single command in your desired target directory:

``` powershell
mrepo new
```

The tool will guide you through the process and help you create a .net mono repository. For more help, please visit [the official documentation](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/README.md).

## The 2S platform

First install the 2S platform command-line interface:

``` powershell
dotnet tool install 42.Platform.Cli --global --prerelease
```

No .NET on your machine? With its first public release, `sform` also comes as an npm package and as one program for Windows, Linux and macOS, see [the ways to install it](/cli/sform#install).

The simplest way is to create an account and build your annotation-based and subscription-based platform today.

``` powershell
sform account
```

`sform account` prints an address and a code to confirm in your browser, and in a terminal also a QR code to scan with your phone. After your first sign-in it says how to create your account: `sform account register`, or on the hosted platform the onboarding of the admin UI. Once you have one, every sign-in names the next steps: on the hosted platform the admin UI, the live demo and this documentation, see [sign in](/cli/sform#sign-in).

In a CI/CD pipeline, `sform` signs in as a machine from environment variables instead, see [sign in from a pipeline](/cli/sform#sign-in-from-a-pipeline).

To integrate it with your application, use our .net SDK, and learn more about it in this documentation. An app in another language gets its configuration as environment variables from `sform run`, see [Node & Python](/platform/documentation/node-python).