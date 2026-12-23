# Masks what a test created during a run in the lines of its log, as they are written: sed -uE -f mask-log.sed. GitHub
# masks its own secrets in a log, but it does not know these. The step Run of the three automation workflows pipes the
# output of the tests through it, and Protect-TestResults.ps1 masks the files afterwards by the same shapes: change both.
# The script also finds a key that a color or a line break splits, and the parts of a secret. A line is all this filter
# sees, so in the log these are left to the suites, which mask a registered secret in what they print.

# The API key of a 2S machine (StructuredApiKey).
s/2s\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/***/g

# An access token (a JWT).
s/eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/***/g

# What sform prints of a machine that signs in with a client secret or a certificate: under its label, and as a member of
# JSON, also inside other JSON or XML (\3: the quote as it is written there). Blanks, line breaks and colors may be around
# the value, each also as JSON writes it, once or more often.
s/((Client secret|Certificate password):([[:space:]]|\\+[nrt]|(\x1b|\\+u001[bB])\[[0-9;]*m)*)[A-Za-z0-9._~+/=-]{12,}/\1***/g
s/((AccessKey|ClientSecret|CertificatePassword|AccessToken|RefreshToken)(\\*("|u0022|&quot;|&#34;))([[:space:]]|\\+[nrt]|(\x1b|\\+u001[bB])\[[0-9;]*m)*:([[:space:]]|\\+[nrt]|(\x1b|\\+u001[bB])\[[0-9;]*m)*\3((\x1b|\\+u001[bB])\[[0-9;]*m)*)[A-Za-z0-9._~+/=-]{12,}/\1***/g
