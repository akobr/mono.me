---
pageClass: dev-guide
---

# Node & Python

**`sform run`** starts your app with its configuration in the environment. Your app reads variables, as it always did, and never learns that a platform is involved.

> No SDK, no `.env` file, no secret on the disk. One command in front of the one you type already.

```bash
sform run exe.northwind.invoicing.production -- npm run dev
```

## Why you'll like it

- **Zero lines of code.** `process.env` in Node, `os.environ` in Python. Go, PHP and Ruby can play too.
- **No `.env` to leak.** The values live in the environment of your app and nowhere else. `sform` writes them to no file and prints none of them.
- **All or nothing.** A secret you may not read stops the start, with the reason. Your app never wakes up with half a configuration.
- **No .NET needed.** `sform` comes from npm, or as one program.

## Install

:::tabs
== npm
```bash
npm install --save-dev @42for.net/sform
npx sform account                     # sign in, in your browser or on your phone
npx sform account set -p house.main   # your default project
```
== one program
```bash
# unpack the archive for your system into a folder on your PATH, then:
sform account                         # sign in, in your browser or on your phone
sform account set -p house.main       # your default project
```
:::

Installed with npm? Then type `npx sform` in the terminal, also where this page says `sform`.

[Install](/cli/sform#install) on the `sform` page has the archives, their checksums, and what a slim Linux needs.

::: warning Almost there
The npm package and the archives arrive with the first public release of `sform`. Until then you build `sform` from the repository with the .NET SDK, see [Install](/cli/sform#install). Everything below works the same, without `npx`; only the container needs the npm package.
:::

You also need the role `ContributorWithSecrets` on the project, because your app gets its secrets too.

## Your first run

Do steps 2 and 3 of the [quick start](quick-start#_2-describe-one-customer-using-one-module) first. Northwind then uses invoicing, in production, with this configuration after the merge:

```json
{ "invoicing": { "currency": "NOK", "retries": 3 } }
```

Your app gets it as two variables. Names go upper case, and `__` stands where a level was:

| In the configuration | In the environment |
| --- | --- |
| `invoicing.currency` | `INVOICING__CURRENCY=NOK` |
| `invoicing.retries` | `INVOICING__RETRIES=3` |
| `db.hosts[0]` | `DB__HOSTS__0=…` |
| `DATABASE_URL` | `DATABASE_URL=…` |

The last row is a handy one: does your framework insist on `DATABASE_URL`? Then call the property that.

:::tabs
== Node
```js
// server.mjs
import { createServer } from 'node:http'

const { INVOICING__CURRENCY: currency, INVOICING__RETRIES: retries } = process.env

createServer((_, response) => response.end(`${currency}, ${Number(retries)} retries\n`)).listen(3000)
```

```bash
npx sform run exe.northwind.invoicing.production -- node server.mjs
```
== Python
```python
# main.py
import os

currency = os.environ["INVOICING__CURRENCY"]
retries = int(os.environ["INVOICING__RETRIES"])

print(f"{currency}, {retries} retries")
```

```bash
sform run exe.northwind.invoicing.production -- python main.py
```
:::

Python prints `NOK, 3 retries`, and Node answers it on `http://localhost:3000`. Every variable is a string, as always in an environment, so numbers and booleans are yours to parse.

## Make it a habit

:::tabs
== package.json
```json
{
  "scripts": {
    "dev": "sform run exe.northwind.invoicing.production -- node --watch server.mjs"
  }
}
```

`npm run dev` starts it all. Inside `scripts`, `sform` needs no `npx`.
== Python tools
```bash
sform run exe.northwind.invoicing.production -- uvicorn main:app --reload
sform run exe.northwind.invoicing.production -- python manage.py runserver
sform run exe.northwind.invoicing.production -- uv run main.py
```

With an active virtual environment, `python` is the one of that environment.
:::

::: tip Secrets ask who you are
On the hosted platform, a configuration with secrets needs a [sign-in](/cli/sform#sign-in) of the last 10 minutes at every start. When yours is older, nothing starts, and `sform` tells you how to sign in again. A context with development values and no secrets never asks.
:::

::: tip Give your laptop a context of its own
`exe.northwind.invoicing.local` inherits everything from Northwind and invoicing, and its own document changes only the database. Nobody debugs against production by accident.
:::

## Typed settings

`pydantic-settings` understands the double underscore, so a whole section becomes an object:

```python
from pydantic import BaseModel
from pydantic_settings import BaseSettings, SettingsConfigDict


class Invoicing(BaseModel):
    currency: str
    retries: int


class Settings(BaseSettings):
    model_config = SettingsConfigDict(env_nested_delimiter="__")

    invoicing: Invoicing


settings = Settings()   # settings.invoicing.retries is the number 3
```

## Your own variables win

Something set already stays as it is, so a quick experiment is one word:

:::tabs
== bash
```bash
INVOICING__CURRENCY=SEK npx sform run exe.northwind.invoicing.production -- node server.mjs
```
== PowerShell
```powershell
$env:INVOICING__CURRENCY = 'SEK'
npx sform run exe.northwind.invoicing.production -- node server.mjs
```
:::

`sform` tells you which variables it kept, so a forgotten one doesn't cost you an afternoon. `--override` turns it around, and `--prefix APP_` puts a prefix in front of every name.

A `.env` file next to your app loses against `sform run` in most loaders (`dotenv`, `node --env-file`, Vite, `python-dotenv`): they leave a variable alone that is there already.

## On a server or in a container

There is nobody to sign in there, so `sform` signs in as a [machine](cli#machines-for-pipelines). Create one that reads this configuration with its secrets, and give the container the `STORYTELLER_*` variables it prints:

```bash
sform account machine create -r --scope secrets-read -a exe.northwind.invoicing.production
```

```dockerfile
FROM node:22-slim
RUN apt-get update && apt-get install -y --no-install-recommends openssl ca-certificates && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY package*.json ./
RUN npm ci --omit=dev
COPY . .
CMD ["node_modules/.bin/sform", "run", "exe.northwind.invoicing.production", "--", "node", "server.mjs"]
```

Here `@42for.net/sform` belongs to `dependencies`, not to `devDependencies`. The image holds no value, and `docker stop` reaches your app. Alpine images don't work, as `sform` needs glibc.

## Good to know

- **It reads once, at the start.** Changed something? Restart the app. An app that follows changes while it runs needs the [.NET provider](configuration) today; loaders for Node and Python are on the [road map](../road-map).
- **What the browser gets is public.** Vite puts every `VITE_*` variable your code uses into the page, and Next.js every `NEXT_PUBLIC_*`. Keep secrets out of such names.
- **Some names are off limits:** `PATH`, `NODE_OPTIONS`, `PYTHONPATH` and friends decide what a program loads, so `sform` refuses to start with them. A configuration shouldn't choose what runs on your laptop.
- **The exit code is your app's.** When `sform` itself stops, it says why, and ends with "Nothing was started."
- **Your app can still talk.** `sform` prints no value, but `console.log(process.env)` does. So does an error page that shows the environment.

## Where next

- [Start an app with its configuration](/cli/sform#start-an-app-with-its-configuration): every option, refusal and exit code.
- [Secrets need more than a credential](/cli/github-action#secrets-need-more-than-a-credential): store a secret, use it in a configuration, and pick which machines get it.
- [Configuration formats](formats): the rules behind the names.
- [TypeScript SDK](typescript-sdk): when your code should talk to the platform itself.
