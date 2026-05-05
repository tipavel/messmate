# MessMate v2 - Login, Roles, Toggle Poll UI

## New features
- Login by member + PIN. Default PIN for seeded/existing users is `1234`.
- Manager role can add/delete members, assign manager/member role, add expenses, add contributions, and edit any member poll.
- Normal member can only vote for their own meal.
- Lunch/Dinner are toggle switches instead of button checkboxes.
- Poll page shows selected date status: lunch count, dinner count, total voted, pending, who voted, and who has not voted.
- Backend protects restricted actions using `X-User-Id` header.

## Server update steps
Upload/overwrite backend + frontend, then run:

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

## Important
`Program.cs` now uses `app.Run();`, so the port comes from your systemd service, e.g. `--urls http://0.0.0.0:5081`.
