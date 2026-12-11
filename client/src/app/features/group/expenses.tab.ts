import { Dialog } from '@angular/cdk/dialog';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { messageOf } from '../../core/api';
import { categoryOf, Expense } from '../../core/models';
import { Online } from '../../core/online';
import { MoneyPipe } from '../../shared/money.pipe';
import { ExpenseDialog, ExpenseDialogData } from './expense.dialog';
import { GroupStore } from './group.store';

@Component({
  selector: 'app-expenses-tab',
  imports: [MoneyPipe, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (undo(); as last) {
      <div class="mb-4 flex items-center justify-between rounded-xl bg-ink px-4 py-3 text-sm text-white" role="status">
        <span>Deleted “{{ last.description }}”.</span>
        <button type="button" class="font-semibold underline" (click)="restore(last)">Undo</button>
      </div>
    }
    @if (error()) {
      <p class="field-error mb-4 text-sm" role="alert">{{ error() }}</p>
    }
    @if (store.expensesResource.isLoading() && store.expenses().length === 0) {
      <p class="text-ink/60">Loading…</p>
    } @else if (store.expenses().length === 0) {
      <div class="card text-center">
        <p class="font-semibold">No expenses yet</p>
        <p class="mt-1 text-sm text-ink/70">Add the first one: who paid, how much, and who it was for.</p>
      </div>
    } @else {
      @for (day of days(); track day.date) {
        <h2 class="mt-4 mb-2 text-xs font-semibold tracking-wide text-ink/50 uppercase">{{ day.date | date: 'EEEE d MMMM y' }}</h2>
        <ul class="card divide-y divide-black/5 p-0">
          @for (expense of day.items; track expense.id) {
            <li>
              <button type="button" class="flex w-full items-center gap-4 px-5 py-3 text-left hover:bg-black/[0.02] disabled:cursor-default"
                      (click)="edit(expense)" [disabled]="!canEdit()" [attr.aria-label]="'Edit ' + expense.description">
                <span class="text-2xl" aria-hidden="true">{{ icon(expense.category) }}</span>
                <span class="min-w-0 flex-1">
                  <span class="block truncate font-semibold">{{ expense.description }}</span>
                  <span class="block text-sm text-ink/60">
                    {{ store.nameOf()(expense.paidByMemberId) }} paid
                    @if (expense.originalCurrency !== store.currency()) {
                      · {{ expense.originalMinor | money: expense.originalCurrency }} at {{ expense.rate }}
                    }
                  </span>
                </span>
                <span class="text-right">
                  <span class="block font-semibold tabular-nums">{{ expense.amountMinor | money: store.currency() }}</span>
                  <span class="block text-xs tabular-nums" [class.text-owed]="mine(expense) > 0" [class.text-owe]="mine(expense) < 0"
                        [class.text-ink/50]="mine(expense) === 0">
                    @if (mine(expense) > 0) { you lent {{ mine(expense) | money: store.currency() }} }
                    @else if (mine(expense) < 0) { you owe {{ -mine(expense) | money: store.currency() }} }
                    @else { not involved }
                  </span>
                </span>
              </button>
            </li>
          }
        </ul>
      }
    }
  `,
})
export class ExpensesTab {
  protected readonly store = inject(GroupStore);
  private readonly dialog = inject(Dialog);
  private readonly online = inject(Online);
  protected readonly undo = signal<Expense | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly canEdit = computed(() => this.online.online() && !this.store.group()?.archived);

  protected readonly days = computed(() => {
    const groups = new Map<string, Expense[]>();
    for (const expense of this.store.expenses()) {
      groups.set(expense.date, [...(groups.get(expense.date) ?? []), expense]);
    }
    return [...groups].map(([date, items]) => ({ date, items }));
  });

  private readonly me = computed(() => this.store.group()?.myMemberId);

  /** What this expense does to my balance: positive if I lent, negative if I owe. */
  protected mine(expense: Expense): number {
    const me = this.me();
    const paid = expense.paidByMemberId === me ? expense.amountMinor : 0;
    const share = expense.shares.find((s) => s.memberId === me)?.amountMinor ?? 0;
    return paid - share;
  }

  protected icon(category: string) {
    return categoryOf(category).icon;
  }

  protected edit(expense: Expense) {
    this.undo.set(null);
    const ref = this.dialog.open<'saved' | 'deleted', ExpenseDialogData>(ExpenseDialog, {
      data: { store: this.store, expense }, ariaLabelledBy: 'expense-title',
    });
    ref.closed.subscribe((result) => {
      if (result === 'deleted') this.undo.set(expense);
    });
  }

  protected async restore(expense: Expense) {
    this.undo.set(null);
    try {
      await this.store.restoreExpense(expense.id);
    } catch (error) {
      this.error.set(messageOf(error));
    }
  }
}
