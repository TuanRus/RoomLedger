# RoomledgerWeb

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 22.2.6.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

## Data source: sample data or the real API

| Command | Data | Sign-in |
|---|---|---|
| `pnpm start` | Sample data in `src/app/core/data` (`dataSource: 'sample'`) | none, role picker at `/preview` |
| `pnpm start:local-api` | Backend on this machine in LocalDev mode, through `proxy.local-api.json` (`/api` → `http://localhost:5000`) | role picker at `/preview` sends `X-Dev-User` |
| `ng build` (production) | API at `environment.production.ts` | Cognito |

Run the backend and the seed first (see `src/backend/README.md`, "LocalDev"). In API mode every landlord and
tenant screen reads the API; fields the API does not have yet show as empty (`API-GAPS.md` lists them).

## Production build and Cognito values

`src/environments/environment.production.ts` ships with placeholders (`YOUR_USERS_POOL_ID`, `YOUR_USERS_CLIENT_ID`).
Replace them with the outputs `UsersPoolId` and `UsersClientId` of the CDK stack `roomledger-{stage}-auth`.

For a deploy build use `pnpm build:prod`: it runs `scripts/check-env.mjs` first and fails with a clear message when
either value is empty or still starts with `YOUR_`. `pnpm check:env` runs only the check. Plain
`pnpm build --configuration production` (used by CI) does not run the check, so CI keeps building with placeholders.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running unit tests

To execute unit tests with the [Vitest](https://vitest.dev/) test runner, use the following command:

```bash
ng test
```

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
ng e2e
```

Angular CLI does not come with an end-to-end testing framework by default. You can choose one that suits your needs.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
