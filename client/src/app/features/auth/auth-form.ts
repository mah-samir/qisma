import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Google sign-in link, shown only when the server has Google keys configured. */
@Component({
  selector: 'app-google-button',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a class="btn-outline w-full" [href]="'/api/auth/google?returnUrl=' + encode(returnUrl())">
      <svg aria-hidden="true" viewBox="0 0 48 48" class="size-4">
        <path fill="#EA4335" d="M24 9.5c3.5 0 6.6 1.2 9.1 3.6l6.8-6.8C35.8 2.4 30.3 0 24 0 14.6 0 6.6 5.4 2.7 13.2l7.9 6.2C12.5 13.6 17.8 9.5 24 9.5z"/>
        <path fill="#4285F4" d="M46.1 24.6c0-1.6-.1-3.1-.4-4.6H24v9h12.4c-.5 2.9-2.2 5.3-4.6 6.9l7.4 5.8c4.3-4 6.9-9.9 6.9-17.1z"/>
        <path fill="#FBBC05" d="M10.6 28.6c-.5-1.4-.8-2.9-.8-4.6s.3-3.2.8-4.6l-7.9-6.2C1 16.6 0 20.2 0 24s1 7.4 2.7 10.8l7.9-6.2z"/>
        <path fill="#34A853" d="M24 48c6.5 0 11.9-2.1 15.9-5.8l-7.4-5.8c-2.1 1.4-4.8 2.3-8.5 2.3-6.2 0-11.5-4.1-13.4-9.8l-7.9 6.2C6.6 42.6 14.6 48 24 48z"/>
      </svg>
      Continue with Google
    </a>
  `,
})
export class GoogleButton {
  readonly returnUrl = input('/groups');
  protected encode(value: string) {
    return encodeURIComponent(value);
  }
}

export function safeReturnUrl(value: string | null | undefined): string {
  // Only paths inside the app, never another site.
  return value && value.startsWith('/') && !value.startsWith('//') ? value : '/groups';
}

export const GOOGLE_ERRORS: Record<string, string> = {
  google: "Google sign-in didn't finish. Please try again.",
  'google-email': "Your Google account didn't share a verified e-mail address.",
  'google-exists': 'An account with this e-mail already exists. Sign in with your password.',
};
