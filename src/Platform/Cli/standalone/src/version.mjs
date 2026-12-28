// Prints the version of sform that this commit builds, as npm writes it.
//   node src/version.mjs
import { readVersion } from './tools.mjs';

console.log(readVersion());
