// app.config.json of a release, next to the executable. The file of the repository fits a developer: a local API, and
// the sign-in of a test environment. A release talks to the hosted platform, and has no authentication section, so that
// the platform names its own sign-in (GET v1/auth/configuration), also when somebody points sform at another deployment.
export const releaseBaseUrl = 'https://api.2s.42for.net/api';

export function toReleaseConfig(config) {
  if (typeof config?.general?.baseUrl !== 'string') {
    throw new Error('app.config.json has no general.baseUrl to replace.');
  }

  const { authentication: _, ...rest } = config;
  return { ...rest, general: { ...config.general, baseUrl: releaseBaseUrl } };
}
