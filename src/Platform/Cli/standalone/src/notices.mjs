// The notices of the NuGet packages inside an executable: what each one is, its copyright, its license, and the files on
// licenses that it brings. Their licenses ask for them next to the program. Those of the .NET runtime are in dotnet/.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

export const noticesFile = 'THIRD-PARTY-PACKAGES.txt';

// The texts in licenses/. A package under another one stops the build, until somebody has read it.
const licenses = ['MIT', 'Apache-2.0', 'BSD-3-Clause'];

// Packages from before the license expressions of NuGet, by the address that they name; read there on 2026-12-28.
const licensesByUrl = {
  'https://github.com/Athari/CsConsoleFormat/blob/master/License.md': { license: 'Apache-2.0' },
  'https://github.com/tomakita/Colorful.Console/blob/master/LICENSE.md': { license: 'MIT', copyright: 'Copyright (c) 2015 Tom Akita' },
  'https://github.com/minhhungit/ConsoleTableExt/blob/master/LICENSE': { license: 'MIT', copyright: 'Copyright (c) 2017 Jin' },
  'https://github.com/dotnet/corefx/blob/master/LICENSE.TXT': { license: 'MIT', copyright: 'Copyright (c) .NET Foundation and Contributors' },
};

const entities = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'" };
const line = '-'.repeat(80);

function readText(file) {
  return readFileSync(file, 'utf8').replace(/^\uFEFF/, '').replace(/\r\n/g, '\n').trim();
}

function readNuspec(folder) {
  const xml = readText(join(folder, readdirSync(folder).find((name) => name.endsWith('.nuspec'))));
  const value = (element) => xml.match(new RegExp(`<${element}(?:\\s[^>]*)?>([^<]*)</${element}>`))?.[1].trim().replace(/&(\w+);/g, (_, name) => entities[name]);

  return {
    authors: value('authors'),
    copyright: value('copyright'),
    url: value('projectUrl'),
    license: xml.match(/<license type="expression"[^>]*>([^<]*)</)?.[1].trim(),
    licenseUrl: value('licenseUrl'),
  };
}

function describe(id, version, folder) {
  const nuspec = readNuspec(folder);
  const known = nuspec.license ? { license: nuspec.license } : licensesByUrl[nuspec.licenseUrl];

  if (!licenses.includes(known?.license)) {
    throw new Error(`The license of ${id} ${version} is '${nuspec.license ?? nuspec.licenseUrl}', which src/notices.mjs does not know.`);
  }

  return {
    title: `${id} ${version}`,
    license: known.license,
    copyright: known.copyright ?? nuspec.copyright ?? `By ${nuspec.authors}`,
    url: nuspec.url,
    files: readdirSync(folder).filter((name) => /^(licen[cs]e|notice|copying|third-?party)/i.test(name)).map((name) => ({ name, text: readText(join(folder, name)) })),
  };
}

// dependencies: the content of the deps.json of the executable; packageFolders: those of NuGet.
export function toNotices(dependencies, packageFolders) {
  const packages = Object.entries(dependencies.libraries)
    .filter(([, library]) => library.type === 'package')
    .sort(([one], [other]) => (one.toLowerCase() < other.toLowerCase() ? -1 : 1))
    .map(([key, library]) => {
      const folder = packageFolders.map((root) => join(root, library.path)).find(existsSync);

      if (!folder) {
        throw new Error(`${key} is not in ${packageFolders.join(' or ')}.`);
      }

      return describe(...key.split('/'), folder);
    });

  if (packages.length === 0) {
    throw new Error('The executable has no package, so it was not read right.');
  }

  // Many packages of one repository bring the same file.
  const files = new Map();

  for (const { title, files: ownFiles } of packages) {
    for (const { name, text } of ownFiles) {
      files.set(text, [...(files.get(text) ?? []), `${title} (${name})`]);
    }
  }

  return [
    'sform holds the NuGet packages below, each under its own license. The texts of the licenses follow the list, then the\nfiles that the packages bring. The license and the notices of the .NET runtime are in the folder dotnet.',
    packages.map(({ title, license, copyright, url }) => [title, `  ${license}`, `  ${copyright}`, ...(url ? [`  ${url}`] : [])].join('\n')).join('\n\n'),
    ...licenses.filter((license) => packages.some((entry) => entry.license === license)).map((license) => `${line}\n${license}\n${line}\n\n${readText(new URL(`./licenses/${license}.txt`, import.meta.url))}`),
    ...[...files].map(([text, owners]) => `${line}\n${owners.join('\n')}\n${line}\n\n${text}`),
    '',
  ].join('\n\n').replace(/\n+$/, '\n');
}
