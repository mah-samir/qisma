// In development the Angular dev server forwards API calls to the ASP.NET Core API, so the browser sees one
// origin and the auth cookie works exactly as it does in the single production container.
// Under Aspire the API's address arrives in services__api__http__0; on its own the API runs on port 5080.
const target = process.env['services__api__http__0'] ?? process.env['services__api__https__0'] ?? 'http://localhost:5080';

export default {
  '/api': { target, secure: false, changeOrigin: false },
  '/signin-google': { target, secure: false },
  '/health': { target, secure: false },
  '/scalar': { target, secure: false },
  '/openapi': { target, secure: false },
};
