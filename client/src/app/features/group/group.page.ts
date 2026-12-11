import { Dialog } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, effect, inject, input } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Online } from '../../core/online';
import { MoneyPipe } from '../../shared/money.pipe';
import { ExpenseDialog, ExpenseDialogData } from './expense.dialog';
import { GroupStore } from './group.store';
import { InviteDialog } from './invite.dialog';

@Component({
  selector: 'app-group',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MoneyPipe],
  providers: [GroupStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.groupResource.error(); as error) {
      <div class="card text-center" role="alert">
        <p class="font-semibold">This group isn't available.</p>
        <p class="mt-1 text-sm text-ink/70">It may have been deleted, or you're not a member.</p>
        <a routerLink="/groups" class="btn-outline mt-4">Back to your groups</a>
      </div>
    } @else if (store.group(); as group) {
      <a routerLink="/groups" class="text-sm text-ink/60 hover:underline">← All groups</a>
      <div class="mt-2 flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 class="text-3xl font-bold tracking-tight">{{ group.name }}</h1>
          <p class="mt-1 text-sm text-ink/60">
            {{ store.activeMembers().length }} people · {{ group.currencyCode }}
            @if (group.archived) { · <span class="font-semibold">Archived</span> }
          </p>
          <ul class="mt-3 flex flex-wrap gap-2" aria-label="Members">
            @for (member of store.activeMembers(); track member.id) {
              <li class="chip" [class.bg-saffron-100]="member.isPlaceholder" [class.text-ink]="member.isPlaceholder"
                  [title]="member.isPlaceholder ? 'Not joined yet' : ''">
                {{ member.isMe ? 'You' : member.displayName }}@if (member.role === 'owner') { <span aria-label="owner">★</span> }
              </li>
            }
          </ul>
        </div>
        <div class="flex flex-wrap items-center gap-2">
          <div class="mr-2 text-right">
            @if (store.balances(); as balances) {
              @if (store.myBalance() === 0) {
                <p class="text-sm text-ink/60">You're settled up</p>
              } @else {
                <p class="text-xs text-ink/60">{{ store.myBalance() > 0 ? 'You are owed' : 'You owe' }}</p>
                <p class="text-xl font-bold tabular-nums" [class.text-owed]="store.myBalance() > 0" [class.text-owe]="store.myBalance() < 0">
                  {{ store.myBalance() | money: group.currencyCode }}
                </p>
              }
            }
          </div>
          @if (store.isOwner() && !group.archived) {
            <button type="button" class="btn-outline" (click)="invite()" [disabled]="!online.online()">Invite</button>
          }
          @if (!group.archived) {
            <button type="button" class="btn-primary" (click)="addExpense()" [disabled]="!online.online()">Add expense</button>
          }
        </div>
      </div>

      <nav class="mt-6 flex gap-1 overflow-x-auto border-b border-black/10" aria-label="Group sections">
        @for (tab of tabs; track tab.path) {
          <a [routerLink]="tab.path" routerLinkActive="border-brand-600 text-brand-700" [routerLinkActiveOptions]="{ exact: true }"
             ariaCurrentWhenActive="page"
             class="-mb-px border-b-2 border-transparent px-4 py-2 text-sm font-semibold whitespace-nowrap text-ink/70 hover:text-ink">
            {{ tab.label }}
          </a>
        }
      </nav>
      <div class="mt-6">
        <router-outlet />
      </div>
    } @else {
      <p class="text-ink/60">Loading…</p>
    }
  `,
})
export class GroupPage {
  readonly groupId = input.required<string>();
  protected readonly store = inject(GroupStore);
  protected readonly online = inject(Online);
  private readonly dialog = inject(Dialog);

  protected readonly tabs = [
    { path: './', label: 'Expenses' },
    { path: 'balances', label: 'Balances' },
    { path: 'activity', label: 'Activity' },
    { path: 'dashboard', label: 'Dashboard' },
  ];

  constructor() {
    effect(() => this.store.open(this.groupId()));
  }

  protected addExpense() {
    this.dialog.open<unknown, ExpenseDialogData>(ExpenseDialog, { data: { store: this.store }, ariaLabelledBy: 'expense-title' });
  }

  protected invite() {
    this.dialog.open(InviteDialog, { data: { store: this.store }, ariaLabelledBy: 'invite-title' });
  }
}
