import { Dialog } from '@angular/cdk/dialog';
import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { GroupSummary } from '../../core/models';
import { Online } from '../../core/online';
import { MoneyPipe } from '../../shared/money.pipe';
import { NewGroupDialog } from './new-group.dialog';

@Component({
  selector: 'app-groups',
  imports: [RouterLink, MoneyPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex items-center justify-between">
      <h1 class="text-2xl font-bold">Your groups</h1>
      <button type="button" class="btn-primary" (click)="newGroup()" [disabled]="!online.online()">New group</button>
    </div>

    @if (groups.isLoading() && !groups.hasValue()) {
      <p class="mt-6 text-ink/60">Loading…</p>
    } @else if (groups.error()) {
      <p class="mt-6 text-owe" role="alert">Couldn't load your groups. <button class="underline" (click)="groups.reload()">Try again</button></p>
    } @else if (active().length === 0) {
      <div class="card mt-6 text-center">
        <p class="text-lg font-semibold">No groups yet</p>
        <p class="mt-1 text-ink/70">Start one for a trip, your flat or a dinner with friends.</p>
      </div>
    } @else {
      <ul class="mt-6 grid gap-4 sm:grid-cols-2">
        @for (group of active(); track group.id) {
          <li>
            <a [routerLink]="['/groups', group.id]" class="card block transition hover:-translate-y-0.5 hover:shadow-md">
              <div class="flex items-start justify-between gap-4">
                <div>
                  <p class="text-lg font-semibold">{{ group.name }}</p>
                  <p class="text-sm text-ink/60">{{ group.memberCount }} people · {{ group.currencyCode }}</p>
                </div>
                <div class="text-right">
                  @if (group.myBalanceMinor === 0) {
                    <p class="text-sm text-ink/60">Settled up</p>
                  } @else {
                    <p class="text-xs text-ink/60">{{ group.myBalanceMinor > 0 ? 'You are owed' : 'You owe' }}</p>
                    <p class="font-semibold tabular-nums" [class.text-owed]="group.myBalanceMinor > 0" [class.text-owe]="group.myBalanceMinor < 0">
                      {{ group.myBalanceMinor | money: group.currencyCode }}
                    </p>
                  }
                </div>
              </div>
            </a>
          </li>
        }
      </ul>
    }
    @if (archived().length > 0) {
      <h2 class="mt-10 text-sm font-semibold text-ink/60">Archived</h2>
      <ul class="mt-2 space-y-1">
        @for (group of archived(); track group.id) {
          <li><a [routerLink]="['/groups', group.id]" class="text-sm underline">{{ group.name }}</a></li>
        }
      </ul>
    }
  `,
})
export class GroupsPage {
  private readonly dialog = inject(Dialog);
  private readonly router = inject(Router);
  protected readonly online = inject(Online);
  protected readonly groups = httpResource<GroupSummary[]>(() => '/api/groups');
  protected readonly active = computed(() => (this.groups.hasValue() ? this.groups.value().filter((g) => !g.archived) : []));
  protected readonly archived = computed(() => (this.groups.hasValue() ? this.groups.value().filter((g) => g.archived) : []));

  protected newGroup() {
    const ref = this.dialog.open<{ id: string }>(NewGroupDialog, { ariaLabelledBy: 'new-group-title' });
    ref.closed.subscribe((group) => {
      if (group) void this.router.navigate(['/groups', group.id]);
    });
  }
}
