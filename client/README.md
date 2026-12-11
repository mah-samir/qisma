# Qisma client (Angular)

The Angular app for Qisma. See the [main README](../README.md) for what it does and how to run everything.

```bash
npm ci
npm start              # ng serve on :4200, proxies /api to the API (Aspire starts this for you)
npm run test:ci        # Vitest unit tests
npm run build          # production build into dist/client/browser
npx playwright test    # end-to-end tests against http://localhost:8080 (docker compose up first)
```

Set `E2E_BASE_URL` to run the end-to-end tests against another address.
