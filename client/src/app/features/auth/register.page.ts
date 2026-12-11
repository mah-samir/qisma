import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { messageOf } from '../../core/api';
import { AuthStore } from '../../core/auth.store';
import { GoogleButton, safeReturnUrl } from './auth-form';

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, GoogleButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto max-w-sm">
      <h1 class="text-2xl font-bold">Create an account</h1>
      <form class="card mt-6 space-y-4" [formGroup]="form" (ngSubmit)="submit()">
        <div>
          <label class="label" for="name">Your name</label>
          <input id="name" class="input" formControlName="displayName" autocomplete="name" />
        </div>
        <div>
          <label class="label" for="email">E-mail</label>
          <input id="email" class="input" type="email" formControlName="email" autocomplete="email" />
        </div>
        <div>
          <label class="label" for="password">Password</label>
          <input id="password" class="input" type="password" formControlName="password" autocomplete="new-password"
                 aria-describedby="password-hint" />
          <p id="password-hint" class="mt-1 text-xs text-ink/60">At least 8 characters, with a lowercase letter and a number.</p>
        </div>
        @if (failure()) {
          <p class="field-error text-sm" role="alert">{{ failure() }}</p>
        }
        <button type="submit" class="btn-primary w-full" [disabled]="busy()">Create account</button>
        @if (auth.googleEnabled()) {
          <app-google-button [returnUrl]="target()" />
        }
      </form>
      <p class="mt-4 text-center text-sm">
        Already have one? <a routerLink="/login" [queryParams]="{ returnUrl: returnUrl() }" class="font-semibold text-brand-700 underline">Sign in</a>
      </p>
    </div>
  `,
})
export class RegisterPage {
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  readonly returnUrl = input<string>();
  protected readonly target = computed(() => safeReturnUrl(this.returnUrl()));
  protected readonly busy = signal(false);
  protected readonly failure = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    displayName: ['', [Validators.required, Validators.maxLength(60)]],
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.minLength(8)]],
  });

  protected async submit() {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.failure.set('Fill in your name, e-mail and a password of at least 8 characters.');
      return;
    }
    this.busy.set(true);
    this.failure.set(null);
    try {
      const { email, password, displayName } = this.form.getRawValue();
      await this.auth.register(email, password, displayName);
      await this.router.navigateByUrl(this.target());
    } catch (error) {
      this.failure.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }
}
