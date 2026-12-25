# QuotesDashboard

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 21.2.34.

A browser-only, zoneless Angular 21 dashboard for the read-only endpoints of the Week-1 Quotes API
(`Day2-JWT-Auth/QuotesApi`).

## Running against the Quotes API

1. Start the backend on its `http` launch profile (`http://localhost:5029`):

   ```bash
   cd ../../Day2-JWT-Auth/QuotesApi
   dotnet run --launch-profile http
   ```

2. Start the dashboard: `npm start` (`ng serve`). `proxy.conf.json` forwards every `/api` request
   from `http://localhost:4200` to `http://localhost:5029`, so the app uses relative URLs and the
   backend needs no CORS configuration.

The proxy only exists in `ng serve`. Production builds call the Azure API directly, at the address in
`src/app/core/config/api.config.ts`, so that API must allow the deployed site's origin through CORS.

## Azure Static Web Apps

`ng build` writes the site to `dist/quotes-dashboard/browser`. That folder is what gets deployed. It
includes `staticwebapp.config.json` (from `public/`), which serves `index.html` for client-side routes
such as `/quotes/5`, so refreshing or opening a deep link works.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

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
