# Day 13 — Angular Signals, Standalone Components and Zoneless Change Detection

## Objective

Build a functional Angular 21 Quotes Dashboard that consumes the existing Week-1 ASP.NET Core Quotes API in this repository.


Work only inside `Day13/AngularSignalsApp/` for application changes. Do not modify the .NET backend or any unrelated Day folders.

## 1. Inspect the existing project and backend first

Before implementing anything:

- Inspect the existing Angular 21 project and its installed dependencies.

- Inspect the actual backend source in `Day2-JWT-Auth/QuotesApi`.

- Verify endpoint routes, request/response contracts, serialization names, and authorization requirements from source code.

- Do not invent API endpoints or property names.

The API contract already identified is:

**GET quotes**

`GET /api/quotes?page=1&size=20`
Response structure:
- `items`: array of quotes

- `page`: current page

- `size`: page size

- `totalCount`: total number of quotes

Each quote contains:

- `id`: number

- `author`: string

- `text`: string

The API uses ASP.NET Core camelCase JSON serialization.
Other available endpoints:

- `GET /api/quotes/{id}` — public read endpoint.

- `POST /api/quotes` — requires the QuotesWrite authorization policy.

- `PUT /api/quotes/{id}` — requires the QuotesWrite authorization policy.

- `DELETE /api/quotes/{id}` — requires the QuotesWrite authorization policy.

The dashboard should initially be read-only. Do not invent authentication credentials or bypass authorization.
The backend HTTP launch profile uses `http://localhost:5029`.
There is no CORS configuration currently present in the backend source. Prefer an Angular development proxy for `/api` rather than changing the backend.

## 2. Angular implementation requirements

Build a clean, responsive Quotes Dashboard.


Use:


- Angular 21.

- Standalone components only; no NgModules.

- `signal()` for writable reactive state.

- `computed()` for derived state.

- `effect()` for a meaningful side effect, such as persisting the search term in localStorage.

- `inject()` for dependency injection instead of constructor injection.

- Angular built-in control flow: `@if`, `@for`, and `@switch`.

- A `track` expression in every `@for` list.

- Zoneless change detection using the Angular 21-supported configuration. Inspect the installed Angular APIs and use the correct provider/configuration.

- No reliance on Zone.js for change detection.



### Required Signals exercise



Create two independent signals:



1. A quotes signal containing the API results.

2. A search-term signal containing the user's search text.



Create a computed signal that filters quotes using both signals.



The template must render the filtered quote list using `@for` and track quotes by their unique `id`.



Demonstrate that the computed value updates when:



- The search-term signal changes.

- The quotes signal changes independently.



Do not use `effect()` to derive the filtered list. Use `computed()` for derived state.



## 3. Dashboard behavior



Implement:



- Load quotes from the real API.

- Search quotes by author and quote text.

- Display the total count returned by the API.

- Loading state.

- Empty API result state.

- No-search-results state.

- API error state with a retry action.

- Responsive layout.



Use `@switch` where it makes sense for rendering application states.



Do not substitute mock data for the real API response.



## 4. API service and proxy



Create a dedicated injectable service for HTTP communication.



Use Angular's `HttpClient` and `inject()`.



Configure an Angular development proxy so requests to `/api` are forwarded to `http://localhost:5029`.



Use a proxy configuration format supported by the installed Angular CLI 21 version and connect it to the development server configuration.



Keep API URLs relative so the application uses the proxy.



## 5. SSR removal



The current scaffold was accidentally generated with SSR enabled.



Convert it into a browser-only application:



- Remove unnecessary SSR configuration from `angular.json`.

- Remove SSR-only dependencies and configuration files when no longer needed.

- Remove server rendering and hydration providers.

- Remove SSR scripts from `package.json`.

- Preserve standalone browser bootstrapping.

- Ensure the final build produces a browser application without server bundles or prerendering.



Do not remove dependencies blindly. Check whether each dependency is still required.



## 6. Testing and verification



Add or update tests to verify:



- The standalone component can be created.

- The computed filter responds when the search signal changes.

- The computed filter responds when the quotes signal changes independently.

- Empty quotes are handled correctly.

- Quote filtering works for author and text.



Run the available test suite and production build. Fix implementation issues before reporting completion.



## 7. Review and safety requirements



- Do not modify any files outside `Day13/AngularSignalsApp/`, except the requested submission evidence under `Day13/Submission/`.

- Do not modify the backend.

- Do not add NgModules.

- Do not hardcode fake API responses.

- Do not introduce unnecessary dependencies.

- Do not use `npm audit fix --force`.

- Preserve existing unrelated Git working-tree changes.

- Report any dependency vulnerabilities separately rather than hiding them.



## 8. Final response



After implementation, provide:



1. A concise list of files created or modified.

2. The complete source code of the standalone component.

3. The complete source code of the API service.

4. The complete relevant Angular configuration, including zoneless setup and proxy.

5. The exact commands executed and their actual results.

6. Any issues discovered and corrected.

7. Any remaining limitations.



Do not claim tests or runtime checks passed unless you actually executed them.
