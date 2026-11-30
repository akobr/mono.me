# Home page of the 2S Platform

The static page for `2s.42for.net`: one HTML file, one style sheet and one script in `site/`. No build, no packages, no requests to another host.

**It describes the platform as it will be at the final release.** Some claims and most names in the code samples don't exist yet, so `index.html` carries `noindex`. Remove `noindex` only when every claim is true.

Look at it locally:

```bash
python -m http.server 4180 --directory docs/2s.42for.net/site
```

- **No third-party scripts.** `2s.42for.net` is the parent domain of the app and the API, so a script there could set cookies for both. The headers in `staticwebapp.config.json` allow only files of the page itself.
- **Colors** of the annotation types and the accent are the admin UI's (`ui.admin/src/app/assets/css/main.css`).
- **Fonts:** Inter and JetBrains Mono (SIL Open Font License), Latin subsets, in `site/fonts` with their licenses.
- **The example** in `page.js` is a small copy of the platform's merge for demonstration. The rules are in `docs/Platform/Storyteller/inheritance.md`.

## Deployment

`.github/workflows/Docs.2s.42for.net.yml` deploys `site/` to Azure Static Web Apps on a push to `main`, or by hand. A pull request is checked and, when it comes from this repository, deployed to a staging environment of the app. The deploy action comments the preview URL on the pull request, and closing the pull request removes it. A pull request from a fork gets no secrets, so it is only checked. The Free plan keeps three staging environments at once.

Once, by hand:

1. Create a Static Web App (Free plan), with no source connected.
2. Create the GitHub environment `prod.42.Docs.2s.42for.net`, allow only `main`, and add the app's deployment token as the secret `AZURE_STATIC_WEB_APPS_API_TOKEN`.
3. Create the GitHub environment `stage.42.Docs.2s.42for.net` with no branch rule (pull request runs use the ref `refs/pull/<n>/merge`), and add the same token as `AZURE_STATIC_WEB_APPS_API_TOKEN`.
4. Add the custom domain `2s.42for.net`: a `CNAME` record to the app's default host name, then validate it in the portal.
