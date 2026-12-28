# ITQAN account API v1

Use the existing evaluator HTTPS origin. All JSON writes require
`Content-Type: application/json`. Responses use `Cache-Control: no-store`.
Authenticated requests use `Authorization: Bearer <accessToken>`.
Account UUIDs are server-generated and stable. Usernames are trimmed and
case-insensitive. They contain 3–64 ASCII letters, digits, dots, underscores,
at signs or hyphens, and start with a letter or digit. Passwords are case-sensitive
and use 12–128 UTF-8 bytes.

| Request | Authorization | Request and success response |
| --- | --- | --- |
| `GET /health` | Public | `200` with `accountAuthentication: "account_v1"` and `devicePairingRecovery` |
| `POST /auth/login` | Public | `{username,password}` → `200` session contract below |
| `POST /auth/refresh` | Refresh token | `{refreshToken}` → `200` replacement session. Use the new access and refresh tokens together |
| `POST /auth/logout` | Refresh token or current access token | `{refreshToken}` or `{}` with bearer → `200 {status:"signed_out"}` |
| `GET /auth/me` | Student or instructor | `200 {account}` |
| `GET /auth/accounts` | Instructor or in-container operator | `200 {accounts:[{id,username,role,revoked}]}` |
| `POST /auth/accounts` | Instructor or in-container operator | `{username,password,role}` → `201 {account}`. Instructors can create students. Operators can also create instructors |
| `POST /auth/accounts/{accountId}/revoke` | Instructor or in-container operator | `{}` → `200 {status:"revoked"}`. Instructors can revoke students. Revocation terminates all sessions |
| `POST /evaluate` | Student | Existing V3 request and evidence response. Ownership comes from the bearer token. Partial evidence, caching and budget controls use the existing evaluator flow |
| `GET /evaluations/{sessionId}` | Student | `200` with the completed cached V3 evidence envelope and usage metadata. `404` covers another student's result, an incomplete evaluation, or a result from an older reference version |

Login and refresh return `{account:{id,username,role},accessToken,refreshToken,expiresIn}`.
The role is `student` or `instructor`. Access tokens last 15 minutes; the refresh
session expires 30 days after login. Refresh atomically rotates both tokens.
Serialize refresh requests and replace the persisted refresh token on success.
Treat an expired or revoked refresh token as signed out. If a connection drops
after the server rotates a token but before the client receives it, sign in again.
Logout revokes one device session. Offline Unity logout erases the local credential
and reports that server revocation could not be confirmed.

Authentication errors use `{error:{code}}`, with optional `message`.
`401` denotes missing or invalid credentials, `403` insufficient permissions,
`409` a duplicate username or conflicting evaluation input, and `429` rate or
resource limits. Honor `Retry-After` when present. Login failures use a common
response for unknown, revoked and invalid accounts. The operator token is only
accepted from loopback for administrative requests. Instructor accounts have
roster access and student account management but cannot assess or retrieve
student transcripts, evidence or results.

Account passwords use salted scrypt. The Railway volume stores password
verifiers, token digests and revocations separately from case references and
evaluation data. V3 storage scopes session IDs to the authenticated account.
Legacy device grants retain their existing separate scope. Unity associates
new local saved consultation inputs with the signed-in account and evaluator
origin. Hosted grades are read via the server's authenticated cache. Treat
app-local consultation files and all volume backups as private data. Use
separate OS profiles for shared Windows machines.

Keep one Railway replica while using the single-writer volume store. Keep
the volume across deployments and protect its backups. A later web app should
use its own same-origin server or gateway with Secure, HttpOnly cookies and CSRF
protection, keeping refresh tokens server-side. No cross-origin browser access
is enabled. Account recovery, password reset, MFA and cross-device browsing
are outside this pilot.
