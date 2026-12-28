# Deploy the ITQAN V3 evaluator to Railway

Use an existing Railway project and an existing empty service. Attach one
private volume at `/data`, keep **one replica**, use the service root `/`, and
set the healthcheck path to `/health` in the service settings. The volume keeps
the accounts, revocations, login sessions, V3 cache, retry state and spend ledger
across restarts. Keep the existing deployment URL and volume. The service uses the
automatically supplied `PORT` and `RAILWAY_VOLUME_MOUNT_PATH`.

Set these service variables in the Railway dashboard:

| Variable | Value |
| --- | --- |
| `GEMINI_API_KEY` | Server-only Gemini credential |
| `CONVAI_API_KEY` | Server-only Convai key. Headsets get short-lived tokens from `POST /convai/token`; see [CONVAI_KEY.md](CONVAI_KEY.md) |
| `ITQAN_EVALUATOR_TOKEN` | Server-only operator token for account provisioning and legacy pairing, at least 32 random bytes in base64url |
| `ITQAN_ENABLE_DEVICE_PAIRING` | Optional, defaults to disabled. Set to `true` temporarily for legacy recovery |
| `RAILWAY_RUN_UID` | `0` for Railway's root-owned volume with the existing Docker image |
| `ITQAN_V3_BUDGET_USD` | Optional cumulative estimated spend cap, defaults to `20` USD; choose a lower value for a pilot |

The hosted endpoint only accepts V3. Unity sends an individual student access
token as `Authorization: Bearer <accessToken>`.
Hosted evaluation defaults to 12 authenticated requests per minute and
two in-flight requests. Adjust `ITQAN_HOSTED_REQUESTS_PER_MINUTE` and
`ITQAN_HOSTED_MAX_IN_FLIGHT` if needed. The existing session request/token caps
and spend ledger also apply. The application ledger is an estimate and covers
this evaluator only. Retain the volume and configure provider quotas separately.

## Commands to run after deployment is approved

From the local UVCS workspace root in PowerShell:

```powershell
npm install -g @railway/cli   # only if Railway CLI is missing
railway login
$stage = node EvaluatorBackend/scripts/stage-railway.mjs
if ($LASTEXITCODE -ne 0 -or -not $stage) { throw 'Could not stage the evaluator' }
railway up "$stage" --path-as-root --project "<project-id>" --environment "<environment>" --service "<service>"
```

The script creates a fresh temporary directory containing only the reusable
Dockerfile, server and runtime modules, and required versioned rubric, schema,
case and prompt files. Upload that directory only. It contains no UVCS metadata,
Unity project, backups, session exports, cache, or credential files.

Once the deploy is healthy, keep the existing Railway HTTPS domain. An
unauthenticated `GET /health` should return 200 and include
`"accountAuthentication":"account_v1"`. An unauthenticated `POST /evaluate`
should return 401.

## Provision the five pilot accounts

After deploying, open an interactive SSH session to the existing evaluator:

```powershell
railway ssh --project "<project-id>" --environment "<environment>" --service "<service>"
```

In that shell:

```sh
cd /app
node EvaluatorBackend/scripts/manage-accounts.mjs pilot
node EvaluatorBackend/scripts/manage-accounts.mjs list
```

The pilot command provisions `pilot-student-01` through `pilot-student-04`
and `pilot-instructor-01`. Generate a different password for each person in a
password manager. Password prompts are hidden. For Quest entry, 20 or more
random letters and digits work well. Store and share each password individually
via the password manager. The command skips existing usernames and keeps the
operator credential in the service environment.

For individual accounts use `node EvaluatorBackend/scripts/manage-accounts.mjs
create <username> <student|instructor>`. To revoke all sessions for one account,
run `node EvaluatorBackend/scripts/manage-accounts.mjs revoke <account-uuid>`.

In Unity Case 01, select **Sign in**, enter the individual account credentials,
then start the session or resume a saved evaluation owned by that account.
**Account → Sign out** ends the current device session. Windows uses DPAPI
and Quest uses Android Keystore to protect the saved refresh token. Desktop
loopback mode keeps its existing workflow. See [the authentication contract](AUTHENTICATION.md)
for roles, storage, renewal, and web integration.

## Legacy recovery

For pre-account records, temporarily enable `ITQAN_ENABLE_DEVICE_PAIRING=true`
and enable **Use Legacy Device Pairing** on the Unity evaluator controller in
a recovery copy of the scene/build. Reuse the previously approved opaque student
ID. Keep the normal scene/build's toggle off. An old cs42 build can also connect
while recovery is enabled. Provision individual accounts before putting the new
build into regular use.

1. On the **OSCE Evaluator Controller** in Case 01, set **V3 Backend Url** to
   `https://<domain>/evaluate`. Save and rebuild for Quest. Desktop can also
   use `ITQAN_EVALUATOR_URL`. Leave the hosted URL unset for desktop loopback.
2. Submit an assessment or open **Saved Evaluation**, then **View Feedback**.
   Give the pairing code displayed there to the instructor.
3. Inside the evaluator's Railway SSH shell, the operator runs:

   ```sh
   cd /app
   node EvaluatorBackend/scripts/manage-accounts.mjs pair <code> <opaque-student-id>
   ```

   Reuse the original opaque ID to recover that student's retry and cache state.
4. Return to the completion screen and select **Retry Evaluation**. Unity
   exchanges the pairing ticket and submits the saved session over HTTPS.

Pairing codes default to five minutes and device grants to one hour.
`ITQAN_PAIRING_TTL_SECONDS` and `ITQAN_CLIENT_SESSION_SECONDS` are optional.
Grants live in memory and expire on client scene unload or backend restart.
Re-pair with the same student ID to recover saved evaluations. No operator or
Gemini credential belongs in Unity or the APK. Disable recovery once the
pre-account sessions are handled.
