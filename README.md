# MeetFlow

AI-powered meeting notes: paste or upload a transcript (.txt, .vtt, .md) and get a summary, decisions and action items with owners and due dates. Edit and track them, filter across meetings.

## Run locally
1. `npm install` (root) and `npm install --prefix frontend`
2. `cp backend/.env.example backend/.env` and set `JWT_SECRET` (`openssl rand -hex 32`) and `OPENROUTER_API_KEY` (free key from openrouter.ai; free models work).
3. `npm run dev` starts the Angular app (http://localhost:4200) and the API (http://localhost:5080, docs at `/scalar/v1`).

Seed users (password `Password123`): `demo@meetflow.test`, `other@meetflow.test`.

Frontend tests: `npm test --prefix frontend`.

Backend details, endpoints and design decisions: [backend/README.md](backend/README.md).

## Interactive API documentation
Open [the Scalar API reference](http://localhost:5080/scalar/v1) while the backend is running. It provides Swagger-style request testing with Bearer authentication, examples, file upload controls and response schemas. Follow [the reviewer testing guide](backend/API_TESTING.md) to exercise accounts, ownership checks, transcripts, AI retries and action tracking. The OpenAPI description is available at `/openapi/v1.json`.


## How I used AI
I used it in both frontend and backend, more for the frontend than the backend even though I am more frontend leaning. And also with the documentation. With backend I used it more on the whole incorporation of AI into the system as this is my first exposure to do so.

## With another week
With another week I would use that time to really get the setup of the project to industry level, as in I would incorporate CI/CD and loads more testing and different checks, such as linter etc. On top of that I would really polish up the frontend, right now as is, it is very very basic. Along with that, also those nice extra features mentioned in the brief, like adding an option to see the source of an AI generated task/decision and such.

## Tech stack used
- Frontend: Angular 21 with TypeScript, HTML and SCSS.
- Backend: C# with ASP.NET Core 10, exposing a REST API.
- Database: SQLite, accessed through Entity Framework Core.
- AI provider: OpenRouter.
- Authentication: JWT bearer tokens and bcrypt password hashing.
- Testing: Vitest for the frontend.
- Development tools: Angular CLI, npm, Git and GitHub.