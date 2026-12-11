import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { messageOf } from '../../core/api';
import { AuthStore } from '../../core/auth.store';
import { GOOGLE_ERRORS, GoogleButton, safeReturnUrl } from './auth-form';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, GoogleButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto max-w-sm">
      <h1 class="text-2xl font-bold">Sign in</h1>
      <form class="card mt-6 space-y-4" [formGroup]="form" (ngSubmit)="submit()">
        <div>
          <label class="label" for="email">E-mail</label>
          <input id="email" class="input" type="email" formControlName="email" autocomplete="email" />
        </div>
        <div>
          <label class="label" for="password">Password</label>
          <input id="password" class="input" type="password" formControlName="password" autocomplete="current-password" />
        </div>
        @if (message()) {
          <p class="field-error text-sm" role="alert">{{ message() }}</p>
        }
        <button type="submit" class="btn-primary w-full" [disabled]="busy()">Sign in</button>
        @if (auth.googleEnabled()) {
          <app-google-button [returnUrl]="target()" />
        }
      </form>
      <p class="mt-4 text-center text-sm">
        New here? <a routerLink="/register" [queryParams]="{ returnUrl: returnUrl() }" class="font-semibold text-brand-700 underline">Create an account</a>
      </p>
    </div>
  `,
})
export class LoginPage {
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  readonly returnUrl = input<string>();
  readonly error = input<string>();

  protected readonly target = computed(() => safeReturnUrl(this.returnUrl()));
  protected readonly busy = signal(false);
  private readonly failure = signal<string | null>(null);
  protected readonly message = computed(() => this.failure() ?? GOOGLE_ERRORS[this.error() ?? ''] ?? null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected async submit() {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.failure.set('Enter your e-mail and password.');
      return;
    }
    this.busy.set(true);
    this.failure.set(null);
    try {
      const { email, password } = this.form.getRawValue();
      await this.auth.login(email, password);
      await this.router.navigateByUrl(this.target());
    } catch (error) {
      this.failure.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }
}
