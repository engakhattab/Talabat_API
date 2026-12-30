# First Admin bootstrap

A new system has no Admin, and there is no Admin registration endpoint. The first one is made on the server, with a
command of the identity host: `--bootstrap-admin <email>`. It replaces the manual database edit this page used to
describe.

## Before you run it

1. **An account.** The person registers normally first (the identity host's registration page), with their own password.
2. **Migrations applied.** The database must be up to date, including `AddRecordEntries`.
3. **The connection string in the environment**, as for the host itself: `ConnectionStrings__TalabatDb`. Without it the
   value in `appsettings.json` is used, which points at a local developer database.

## The command

With a published identity host, from its folder:

```bash
ConnectionStrings__TalabatDb="<connection string>" dotnet Talabat.Identity.dll --bootstrap-admin <email>
```

From the source tree on a developer machine:

```bash
dotnet run --project src/Talabat/Talabat.Identity -- --bootstrap-admin <email>
```

It takes exactly the flag and one email. It runs in any environment, Production included, does its work and exits; it
does not start the web host.

## What it does

In one transaction it gives the account the `Admin` capability and the `Admin` role, refreshes its security stamp, and
writes an `AdminGranted` entry in the Record with the operator as actor (no user id). The roles are created first if the
database has none. It prints the user's id. That person must sign in again, then use the `talabat-admin-spa` client with
the `admin.api` scope.

## Refusals

| Exit code | Message | What to do |
|---|---|---|
| 1 | `refused [ActiveAdminExists]` | An active Admin already exists. The command only makes the first one; do not work around it. A deactivated or deleted Admin does not count. |
| 1 | `refused [UserNotFound]` | No active account has this email. Check the spelling, have the person register, or check that the account is not deactivated or deleted. |
| 1 | `failed [<exception type>]` | Check the connection string, that the database is reachable and that migrations are applied, then run it again. That is always safe: if the first run did go through after all, the second one says `ActiveAdminExists`. |
| 2 | `failed [invalid_command]` | Use exactly `--bootstrap-admin <email>`. |

## What it never does

- It never creates an account and never sets, changes, reads out or prints a password.
- It never makes a second Admin while one is active.
- It never removes anyone's Admin capability.

**One limit:** two runs at the same moment with two different accounts are not prevented; both could succeed. Run it
once, by one person.
