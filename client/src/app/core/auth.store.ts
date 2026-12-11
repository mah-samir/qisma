import { computed, inject } from '@angular/core';
import { Router } from '@angular/router';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { Api } from './api';
import { Session, User } from './models';

interface AuthState {
  user: User | null;
  googleEnabled: boolean;
  loaded: boolean;
}

export const AuthStore = signalStore(
  { providedIn: 'root' },
  withState<AuthState>({ user: null, googleEnabled: false, loaded: false }),
  withComputed(({ user }) => ({
    signedIn: computed(() => user() !== null),
    isDemo: computed(() => user()?.isDemo ?? false),
  })),
  withMethods((store, api = inject(Api), router = inject(Router)) => {
    const apply = (session: Session) =>
      patchState(store, { user: session.user, googleEnabled: session.googleEnabled, loaded: true });

    return {
      /** Asks the API who is signed in; this also sets the antiforgery cookie the app sends back on writes. */
      async load() {
        try {
          apply(await api.session());
        } catch {
          // Offline on a cold start: keep going, the service worker serves what it has.
          patchState(store, { loaded: true });
        }
      },
      async login(email: string, password: string) {
        apply(await api.login({ email, password }));
      },
      async register(email: string, password: string, displayName: string) {
        apply(await api.register({ email, password, displayName }));
      },
      async startDemo() {
        apply(await api.startDemo());
      },
      async logout() {
        try {
          await api.logout();
        } finally {
          await clearCachedApiData();
          patchState(store, { user: null });
          await router.navigateByUrl('/');
          await this.load();
        }
      },
      /** Called when the API answers 401, for example after a demo expired. */
      signedOut() {
        patchState(store, { user: null });
      },
    };
  }),
);

/** The service worker keeps API answers for offline viewing; they must not outlive the sign-in on a shared device. */
async function clearCachedApiData() {
  if (typeof caches === 'undefined') return;
  const keys = await caches.keys();
  await Promise.all(keys.filter((k) => k.includes(':data:')).map((k) => caches.delete(k)));
}
