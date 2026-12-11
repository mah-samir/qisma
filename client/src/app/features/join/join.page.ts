import { ChangeDetectionStrategy, Component, inject, input, resource, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Api, messageOf, problemOf } from '../../core/api';
import { AuthStore } from '../../core/auth.store';

@Component({
  selector: 'app-join',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto max-w-md">
      @if (preview.hasValue()) {
        @let invite = preview.value();
        <div class="card space-y-4 text-center">
          <p class="text-sm text-ink/60">{{ invite.invitedBy }} invited you to</p>
          <h1 class="text-2xl font-bold">{{ invite.groupName }}</h1>
          <p class="text-sm text-ink/70">
            {{ invite.memberCount }} people
            @if (invite.placeholderName) { · you'll join as <strong>{{ invite.placeholderName }}</strong> }
          </p>
          @if (auth.signedIn() && !auth.isDemo()) {
            <button type="button" class="btn-primary w-full" (click)="join()" [disabled]="busy()">Join the group</button>
          } @else {
            <p class="text-sm">Sign in or create an account to join.</p>
            <div class="flex gap-2">
              <a routerLink="/register" [queryParams]="{ returnUrl: here() }" class="btn-primary flex-1">Create account</a>
              <a routerLink="/login" [queryParams]="{ returnUrl: here() }" class="btn-outline flex-1">Sign in</a>
            </div>
          }
          @if (error()) {
            <p class="field-error text-sm" role="alert">{{ error() }}</p>
          }
        </div>
      } @else if (preview.error()) {
        <div class="card text-center" role="alert">
          <p class="font-semibold">This invite link doesn't work any more.</p>
          <p class="mt-1 text-sm text-ink/70">It may have expired or already been used. Ask for a new one.</p>
        </div>
      } @else {
        <p class="text-center text-ink/60">Checking the invite…</p>
      }
    </div>
  `,
})
export class JoinPage {
  readonly token = input.required<string>();
  protected readonly auth = inject(AuthStore);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly preview = resource({
    params: () => this.token(),
    loader: ({ params }) => this.api.previewInvite(params),
  });

  protected here() {
    return `/join/${this.token()}`;
  }

  protected async join() {
    this.busy.set(true);
    try {
      const result = await this.api.acceptInvite(this.token());
      await this.router.navigate(['/groups', result.groupId]);
    } catch (error) {
      this.error.set(problemOf(error).status === 410 ? 'This invite link has expired.' : messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }
}
