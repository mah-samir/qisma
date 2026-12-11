import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { messageOf } from '../../core/api';
import { AuthStore } from '../../core/auth.store';

@Component({
  selector: 'app-home',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="grid items-center gap-10 py-8 md:grid-cols-2">
      <div>
        <p class="chip mb-4">For trips, flatmates and friends</p>
        <h1 class="text-4xl font-bold tracking-tight md:text-5xl">Split shared costs without the awkward maths.</h1>
        <p class="mt-4 text-lg text-ink/70">
          Add what each person paid, split it equally, by amounts, percentages or shares, in any currency.
          Qisma works out who owes whom with the fewest payments.
        </p>
        <div class="mt-8 flex flex-wrap gap-3">
          <button type="button" class="btn-accent px-6 py-3 text-base" (click)="tryDemo()" [disabled]="starting()">
            {{ starting() ? 'Setting up your demo…' : 'Try the demo' }}
          </button>
          <a routerLink="/register" class="btn-outline px-6 py-3 text-base">Create an account</a>
        </div>
        <p class="mt-3 text-sm text-ink/60">No sign-up for the demo. You get two sample groups to play with for a day.</p>
        @if (error()) {
          <p class="field-error text-sm" role="alert">{{ error() }}</p>
        }
      </div>
      <div class="card space-y-3" aria-label="Example: a trip to Dahab">
        <p class="text-sm font-semibold text-ink/60">Dahab trip · settle up</p>
        @for (row of example; track row.from) {
          <div class="flex items-center justify-between rounded-xl bg-paper px-4 py-3">
            <span><strong>{{ row.from }}</strong> pays <strong>{{ row.to }}</strong></span>
            <span class="font-semibold tabular-nums">{{ row.amount }}</span>
          </div>
        }
        <p class="text-xs text-ink/50">An example: four friends, a week of shared costs, three payments to settle everything.</p>
      </div>
    </section>
    <section class="grid gap-4 py-6 sm:grid-cols-3">
      @for (feature of features; track feature.title) {
        <div class="card">
          <p class="text-2xl" aria-hidden="true">{{ feature.icon }}</p>
          <h2 class="mt-2 font-semibold">{{ feature.title }}</h2>
          <p class="mt-1 text-sm text-ink/70">{{ feature.text }}</p>
        </div>
      }
    </section>
  `,
})
export class HomePage {
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  protected readonly starting = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly example = [
    { from: 'Laila', to: 'You', amount: 'EGP 2,141.50' },
    { from: 'Sara', to: 'Omar', amount: 'EGP 1,312.25' },
    { from: 'Laila', to: 'Omar', amount: 'EGP 466.00' },
  ];

  protected readonly features = [
    { icon: '🧮', title: 'Exact to the piastre', text: 'Every split adds up to the total. Leftover piastres are shared out fairly, never lost.' },
    { icon: '💱', title: 'Any currency', text: "Paid in dollars on a trip in pounds? Qisma suggests the day's rate, and you can change it." },
    { icon: '📱', title: 'Works on your phone', text: 'Install it like an app and check balances even without a connection.' },
  ];

  protected async tryDemo() {
    this.starting.set(true);
    this.error.set(null);
    try {
      await this.auth.startDemo();
      await this.router.navigateByUrl('/groups');
    } catch (error) {
      this.error.set(messageOf(error));
    } finally {
      this.starting.set(false);
    }
  }
}
