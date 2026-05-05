# MessMate v2 Clean Working

Fixes included:
- Backend compile error fixed: removed `if (auth is not Ok)` pattern.
- Uses `Results.Ok(...)` and explicit manager/member permission checks.
- Frontend login load fixed: login page loads member list without requiring auth.
- Toggle poll UI, selected-date vote status, roles, PIN login.

Default PIN for all seeded members: `1234`
First seeded member `Pavel` is manager.

## Deploy on VPS

```bash
cd /root/messmate/backend/MessMate.Api
dotnet publish -c Release -o out
systemctl restart messmate

cd /root/messmate/frontend
npm install
npm run build
rm -rf /var/www/messmate/frontend/*
cp -r dist/* /var/www/messmate/frontend/
systemctl restart nginx
```
