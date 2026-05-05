# MessMate Clean Final with SQLite Database

## Backend
```bat
cd backend\MessMate.Api
dotnet restore
dotnet run
```
Backend runs at: `http://localhost:5078`

Data is saved in SQLite file: `backend/MessMate.Api/bin/.../messmate.db`

## Frontend
```bat
cd frontend
npm install
npm run dev
```
Open: `http://localhost:5173`

## Included
- SQLite persistent database
- Date-wise lunch/dinner poll, OFF by default
- Personal guest lunch/dinner under each member
- Contributions and expenses
- System balance = total contribution - total expense
- Member balance = contribution - meal cost
- Excel/PDF/Image report downloads
- Responsive UI with fixed sidebar/mobile menu
