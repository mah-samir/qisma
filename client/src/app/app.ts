import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';
import { AuthStore } from './core/auth.store';
import { Online } from './core/online';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a href="#main" class="sr-only focus:not-sr-only focus:absolute focus:m-2 focus:rounded focus:bg-white focus:p-2">Skip to content</a>
    <header class="sticky top-0 z-10 border-b border-black/5 bg-paper/90 backdrop-blur">
      <div class="mx-auto flex max-w-5xl items-center justify-between px-4 py-3">
        <a [routerLink]="auth.signedIn() ? '/groups' : '/'" class="flex items-center gap-2 text-lg font-bold tracking-tight">
          <img src="icons/icon-72x72.png" alt="" class="size-8 rounded-lg" />
          Qisma
        </a>
        @if (auth.signedIn()) {
          <div class="flex items-center gap-3 text-sm">
            <span class="hidden text-ink/70 sm:inline">{{ auth.user()?.displayName }}</span>
            <button type="button" class="btn-ghost" (click)="auth.logout()">Sign out</button>
          </div>
        } @else {
          <nav class="flex items-center gap-2 text-sm">
            <a routerLink="/login" class="btn-ghost">Sign in</a>
          </nav>
        }
      </div>
      @if (auth.isDemo()) {
        <p class="bg-saffron-100 px-4 py-2 text-center text-sm" role="status">
          You're in the demo. Change anything you like; it's all deleted after a day.
        </p>
      }
      @if (!online.online()) {
        <p class="bg-ink px-4 py-2 text-center text-sm text-white" role="status">
          You're offline. You can look at what you loaded before; adding things needs a connection.
        </p>
      }
    </header>
    <main id="main" class="mx-auto max-w-5xl px-4 py-6">
      <router-outlet />
    </main>
    <footer class="mx-auto max-w-5xl px-4 pb-8 text-xs text-ink/50">
      Qisma is a portfolio project. <a href="https://www.exchangerate-api.com" class="underline">Rates By Exchange Rate API</a>.
    </footer>
  `,
})
export class App {
  protected readonly auth = inject(AuthStore);
  protected readonly online = inject(Online);
}
