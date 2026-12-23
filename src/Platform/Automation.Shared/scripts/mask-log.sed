# Masks what a test created during a run in the lines of its log, as they are written: sed -uE -f mask-log.sed. GitHub
# masks its own secrets in a log, but it does not know these. The step Run of the three automation workflows pipes the
# output of the tests through it, and Protect-TestResults.ps1 masks the files afterwards (the shapes are the same there).

# The API key of a 2S machine (StructuredApiKey).
s/2s\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/***/g

# An access token (a JWT).
s/eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/***/g

# What sform prints of a machine that signs in with a client secret or a certificate.
s/((Client secret|Certificate password):[[:blank:]]*)[A-Za-z0-9._~+/=-]{12,}/\1***/g
s/("(AccessKey|ClientSecret|CertificatePassword|AccessToken|RefreshToken)"[[:blank:]]*:[[:blank:]]*")[A-Za-z0-9._~+/=-]{12,}/\1***/g
