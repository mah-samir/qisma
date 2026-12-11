import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { messageOf, newKey, problemOf, today } from '../../core/api';
import { toMajor } from '../../core/money';
import { GroupStore } from './group.store';

export interface PaymentDialogData {
  store: GroupStore;
  fromMemberId?: string;
  toMemberId?: string;
  amountMinor?: number;
}

/** Records money that changed hands outside the app (cash, InstaPay, a bank transfer). */
@Component({
  selector: 'app-payment-dialog',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="dialog-panel space-y-4" [formGroup]="form" (ngSubmit)="save()">
      <h2 id="payment-title" class="text-xl font-bold">Record a payment</h2>
      <p class="text-sm text-ink/70">Qisma doesn't move money. Record a payment once it's been made, in cash or by transfer.</p>
      <div class="grid grid-cols-2 gap-3">
        <div>
          <label class="label" for="from">Who paid</label>
          <select id="from" class="input" formControlName="fromMemberId">
            @for (member of data.store.activeMembers(); track member.id) {
              <option [value]="member.id">{{ member.isMe ? 'You' : member.displayName }}</option>
            }
          </select>
        </div>
        <div>
          <label class="label" for="to">Paid to</label>
          <select id="to" class="input" formControlName="toMemberId">
            @for (member of data.store.activeMembers(); track member.id) {
              <option [value]="member.id">{{ member.isMe ? 'You' : member.displayName }}</option>
            }
          </select>
        </div>
      </div>
      <div class="grid grid-cols-2 gap-3">
        <div>
          <label class="label" for="payment-amount">Amount ({{ currency }})</label>
          <input id="payment-amount" class="input tabular-nums" type="number" inputmode="decimal" min="0" step="any" formControlName="amount" />
        </div>
        <div>
          <label class="label" for="payment-date">Date</label>
          <input id="payment-date" class="input" type="date" formControlName="date" />
        </div>
      </div>
      <div>
        <label class="label" for="note">Note (optional)</label>
        <input id="note" class="input" formControlName="note" maxlength="200" placeholder="InstaPay, cash…" />
      </div>
      @if (error()) {
        <p class="field-error text-sm" role="alert">{{ error() }}</p>
      }
      <div class="flex justify-end gap-2">
        <button type="button" class="btn-ghost" (click)="dialog.close()">Cancel</button>
        <button type="submit" class="btn-primary" [disabled]="busy()">Record payment</button>
      </div>
    </form>
  `,
})
export class PaymentDialog {
  protected readonly data = inject<PaymentDialogData>(DIALOG_DATA);
  protected readonly dialog = inject(DialogRef);
  protected readonly currency = this.data.store.currency();
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private key = newKey();

  private readonly me = this.data.store.group()?.myMemberId ?? '';
  protected readonly form = inject(NonNullableFormBuilder).group({
    fromMemberId: [this.data.fromMemberId ?? this.me],
    toMemberId: [this.data.toMemberId ?? this.data.store.activeMembers().find((m) => m.id !== this.me)?.id ?? ''],
    amount: [this.data.amountMinor ? toMajor(this.data.amountMinor, this.currency) : (null as number | null), [Validators.required, Validators.min(0.001)]],
    date: [today()],
    note: [''],
  });

  protected async save() {
    const v = this.form.getRawValue();
    if (v.fromMemberId === v.toMemberId) return this.error.set('Pick two different people.');
    if (!v.amount || v.amount <= 0) return this.error.set('Enter an amount above zero.');
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.data.store.recordPayment(v.fromMemberId, v.toMemberId, v.amount, v.date, v.note.trim() || null, this.key);
      this.dialog.close(true);
    } catch (error) {
      this.error.set(messageOf(error));
      const status = problemOf(error).status;
      if (status && status < 500) this.key = newKey();
    } finally {
      this.busy.set(false);
    }
  }
}
