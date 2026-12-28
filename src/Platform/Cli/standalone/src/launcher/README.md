# sform

The command line of the [2S Platform](https://2s.42for.net), without .NET.

```bash
npm install --save-dev @42for.net/sform

npx sform account
npx sform run exe.shop.web.production -- npm run dev
```

`sform run` reads the resolved configuration of a key and starts your app with its values as environment variables. No value is written to a file or to the output, and `sform` ends with the exit code of the app.

npm installs the program for your system as an optional dependency: Windows, Linux (glibc) and macOS, each for x64 and arm64.

- [Node and Python apps](https://42for.net/platform/documentation/node-python)
- [All commands](https://42for.net/cli/sform)
