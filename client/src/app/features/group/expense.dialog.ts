import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, newKey, problemOf, today } from '../../core/api';
import { CATEGORIES, Expense, SaveExpense, SplitType } from '../../core/models';
import { CURRENCY_CODES, hasTooManyDecimals, minorDigits, toMajor, toMinor } from '../../core/money';
import { previewSplit } from '../../core/split';
import { MoneyPipe } from '../../shared/money.pipe';
import { GroupStore } from './group.store';

export interface ExpenseDialogData {
  store: GroupStore;
  expense?: Expense;
}

type PartForm = FormGroup<{
  memberId: FormControl<string>;
  name: FormControl<string>;
  included: FormControl<boolean>;
  value: FormControl<number | null>;
}>;

const SPLIT_TYPES: { id: SplitType; label: string; hint: string }[] = [
  { id: 'equal', label: 'Equally', hint: 'Everyone ticked pays the same.' },
  { id: 'exact', label: 'By amount', hint: 'Type what each person owes. It has to add up to the total.' },
  { id: 'percentage', label: 'By %', hint: 'Percentages have to add up to 100.' },
  { id: 'shares', label: 'By shares', hint: 'For example 2 for a double room and 1 for a single.' },
];

/**
 * Add or edit an expense. The split preview runs the same allocation as the server, so the amounts shown next
 * to each person are exactly what will be saved.
 */
@Component({
  selector: 'app-expense-dialog',
  imports: [ReactiveFormsModule, MoneyPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="dialog-panel space-y-5" [formGroup]="form" (ngSubmit)="save()">
      <h2 id="expense-title" class="text-xl font-bold">{{ editing ? 'Edit expense' : 'Add an expense' }}</h2>

      @if (notice()) {
        <p class="rounded-xl bg-saffron-100 p-3 text-sm" role="status">{{ notice() }}</p>
      }

      <div>
        <label class="label" for="description">What was it for?</label>
        <input id="description" class="input" formControlName="description" placeholder="Dinner, taxi, rent…" maxlength="120" />
      </div>

      <div class="grid grid-cols-[1fr_auto] gap-3">
        <div>
          <label class="label" for="amount">Amount</label>
          <input id="amount" class="input tabular-nums" type="number" inputmode="decimal" min="0" [step]="step()"
                 formControlName="amount" [attr.aria-invalid]="amountError() ? true : null" aria-describedby="amount-error" />
        </div>
        <div>
          <label class="label" for="currency">Currency</label>
          <select id="currency" class="input" formControlName="currency">
            @for (code of currencies; track code) {
              <option [value]="code">{{ code }}</option>
            }
          </select>
        </div>
      </div>
      @if (amountError()) {
        <p id="amount-error" class="field-error -mt-3">{{ amountError() }}</p>
      }

      @if (foreign()) {
        <div class="rounded-xl bg-brand-50 p-3">
          <label class="label" for="rate">1 {{ value().currency }} = ? {{ groupCurrency }}</label>
          <input id="rate" class="input tabular-nums" type="number" inputmode="decimal" min="0" step="any" formControlName="rate" />
          <p class="mt-1 text-xs text-ink/70">
            @switch (rateState()) {
              @case ('loading') { Looking up today's rate… }
              @case ('live') { Today's rate. Change it to what you actually paid if it was different. }
              @case ('stored') { The rates service didn't answer, so this is the last rate we saw. Check it. }
              @case ('missing') { Couldn't get a rate right now. Type the one you paid. }
              @default { The rate you typed. }
            }
          </p>
          @if (convertedMinor() > 0) {
            <p class="mt-1 text-sm font-semibold">= {{ convertedMinor() | money: groupCurrency }}</p>
          }
        </div>
      }

      <div class="grid grid-cols-2 gap-3">
        <div>
          <label class="label" for="date">Date</label>
          <input id="date" class="input" type="date" formControlName="date" />
        </div>
        <div>
          <label class="label" for="category">Category</label>
          <select id="category" class="input" formControlName="category">
            @for (category of categories; track category.id) {
              <option [value]="category.id">{{ category.icon }} {{ category.label }}</option>
            }
          </select>
        </div>
      </div>

      <div>
        <label class="label" for="paid-by">Paid by</label>
        <select id="paid-by" class="input" formControlName="paidByMemberId">
          @for (member of data.store.activeMembers(); track member.id) {
            <option [value]="member.id">{{ member.isMe ? 'You' : member.displayName }}</option>
          }
        </select>
      </div>

      <fieldset>
        <legend class="label">Split</legend>
        <div class="flex rounded-xl bg-black/5 p-1" role="radiogroup" aria-label="How to split">
          @for (type of splitTypes; track type.id) {
            <label class="flex-1 cursor-pointer rounded-lg px-2 py-1.5 text-center text-sm font-semibold has-checked:bg-white has-checked:shadow-sm has-focus-visible:outline-2 has-focus-visible:outline-brand-500">
              <input type="radio" class="sr-only" formControlName="splitType" [value]="type.id" />
              {{ type.label }}
            </label>
          }
        </div>
        <p class="mt-1 text-xs text-ink/60">{{ splitHint() }}</p>

        <ul class="mt-3 divide-y divide-black/5" formArrayName="parts">
          @for (part of parts.controls; track part.controls.memberId.value; let i = $index) {
            <li class="flex items-center gap-3 py-2" [formGroupName]="i">
              <label class="flex flex-1 items-center gap-2 text-sm">
                <input type="checkbox" class="size-4 accent-brand-600" formControlName="included" />
                {{ part.controls.name.value }}
              </label>
              @if (value().splitType !== 'equal' && part.controls.included.value) {
                <input class="input w-24 text-right tabular-nums" type="number" inputmode="decimal" min="0" step="any"
                       formControlName="value" [attr.aria-label]="valueLabel() + ' for ' + part.controls.name.value"
                       [placeholder]="value().splitType === 'shares' ? '1' : '0'" />
                <span class="w-6 text-xs text-ink/60">{{ value().splitType === 'percentage' ? '%' : value().splitType === 'shares' ? '×' : '' }}</span>
              }
              <span class="w-28 text-right text-sm tabular-nums" [class.text-ink/40]="!part.controls.included.value">
                {{ shareOf(i) | money: groupCurrency }}
              </span>
            </li>
          }
        </ul>

        @if (preview().message; as message) {
          <p class="mt-2 rounded-lg px-3 py-2 text-sm font-semibold" role="status" aria-live="polite"
             [class.bg-saffron-100]="preview().remaining > 0" [class.bg-red-50]="preview().remaining <= 0" [class.text-owe]="preview().remaining < 0">
            @switch (value().splitType) {
              @case ('exact') { {{ abs(remainingMinor()) | money: value().currency }} {{ message }} }
              @case ('percentage') { {{ abs(preview().remaining) }}% {{ message }} }
              @default { {{ message }} }
            }
          </p>
        }
      </fieldset>

      @if (error()) {
        <p class="field-error text-sm" role="alert">{{ error() }}</p>
      }

      <div class="flex items-center justify-between gap-2">
        <div>
          @if (editing) {
            <button type="button" class="btn-ghost text-owe" (click)="remove()" [disabled]="busy()">Delete</button>
          }
        </div>
        <div class="flex gap-2">
          <button type="button" class="btn-ghost" (click)="dialog.close()">Cancel</button>
          <button type="submit" class="btn-primary" [disabled]="busy()">{{ editing ? 'Save changes' : 'Add expense' }}</button>
        </div>
      </div>
    </form>
  `,
})
export class ExpenseDialog {
  protected readonly data = inject<ExpenseDialogData>(DIALOG_DATA);
  protected readonly dialog = inject<DialogRef<'saved' | 'deleted'>>(DialogRef);
  private readonly api = inject(Api);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly currencies = CURRENCY_CODES;
  protected readonly categories = CATEGORIES;
  protected readonly splitTypes = SPLIT_TYPES;
  protected readonly groupCurrency = this.data.store.currency();
  protected readonly editing = !!this.data.expense;
  private eTag = this.data.expense?.eTag ?? '';
  private idempotencyKey = newKey();

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly rateState = signal<'loading' | 'live' | 'stored' | 'missing' | 'typed'>('typed');

  protected readonly parts = new FormArray<PartForm>([]);
  protected readonly form = this.fb.group({
    description: ['', [Validators.required, Validators.maxLength(120)]],
    amount: this.fb.control<number | null>(null, [Validators.required, Validators.min(0.001)]),
    currency: [this.groupCurrency],
    rate: this.fb.control<number | null>(null),
    date: [today(), Validators.required],
    category: ['other'],
    paidByMemberId: [this.data.store.group()?.myMemberId ?? ''],
    splitType: this.fb.control<SplitType>('equal'),
    parts: this.parts,
  });

  protected readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() }) as () => ReturnType<typeof this.form.getRawValue>;

  protected readonly foreign = computed(() => this.value().currency !== this.groupCurrency);
  protected readonly step = computed(() => 1 / 10 ** minorDigits(this.value().currency ?? this.groupCurrency));
  protected readonly splitHint = computed(() => SPLIT_TYPES.find((t) => t.id === this.value().splitType)?.hint ?? '');
  protected readonly valueLabel = computed(() =>
    ({ equal: '', exact: 'Amount', percentage: 'Percentage', shares: 'Shares' })[this.value().splitType ?? 'equal']);

  protected readonly amountError = computed(() => {
    const { amount, currency } = this.value();
    if (amount == null || !this.form.controls.amount.touched) return null;
    if (amount <= 0) return 'Enter an amount above zero.';
    if (hasTooManyDecimals(amount, currency ?? this.groupCurrency)) {
      return `${currency} has ${minorDigits(currency ?? this.groupCurrency)} decimal places at most.`;
    }
    return null;
  });

  protected readonly convertedMinor = computed(() => {
    const { amount, currency, rate } = this.value();
    if (!amount || amount <= 0 || !currency) return 0;
    if (currency === this.groupCurrency) return toMinor(amount, currency);
    if (!rate || rate <= 0) return 0;
    return toMinor(toMinor(amount, currency) / 10 ** minorDigits(currency) * rate, this.groupCurrency);
  });

  private readonly included = computed(() => (this.value().parts ?? []).map((p, i) => ({ ...p, index: i })).filter((p) => p.included));

  protected readonly preview = computed(() => {
    const { splitType, amount, currency } = this.value();
    const values = this.included().map((p) => p.value ?? (splitType === 'shares' ? 1 : 0));
    return previewSplit(splitType ?? 'equal', amount ?? 0, currency ?? this.groupCurrency, this.convertedMinor(), values);
  });

  protected readonly remainingMinor = computed(() => this.preview().remaining);

  protected shareOf(index: number): number {
    const position = this.included().findIndex((p) => p.index === index);
    return position < 0 ? 0 : (this.preview().amounts[position] ?? 0);
  }

  protected abs(value: number) {
    return Math.abs(value);
  }

  constructor() {
    for (const member of this.data.store.activeMembers()) {
      this.parts.push(this.fb.group({
        memberId: [member.id],
        name: [member.isMe ? 'You' : member.displayName],
        included: [true],
        value: this.fb.control<number | null>(null),
      }));
    }
    if (this.data.expense) {
      this.load(this.data.expense);
    }

    // Switching split type starts the typed values afresh: amounts and percentages empty, shares at 1.
    let lastType = this.form.controls.splitType.value;
    this.form.controls.splitType.valueChanges.subscribe((type) => {
      if (type === lastType) return;
      lastType = type;
      for (const part of this.parts.controls) {
        part.controls.value.setValue(type === 'shares' ? 1 : null);
      }
    });

    // Suggest the day's rate when a foreign currency is picked.
    effect(() => {
      const currency = this.value().currency;
      if (!currency || currency === this.groupCurrency || this.form.controls.rate.dirty) return;
      void this.suggestRate(currency);
    });
  }

  private loadedRateFor: string | null = null;

  private async suggestRate(currency: string) {
    if (this.loadedRateFor === currency) return;
    this.loadedRateFor = currency;
    this.rateState.set('loading');
    try {
      const quote = await this.api.rate(currency, this.groupCurrency);
      if (this.form.controls.currency.value !== currency) return;
      this.form.controls.rate.setValue(quote.rate);
      this.rateState.set(quote.source === 'stored' ? 'stored' : 'live');
    } catch {
      this.rateState.set('missing');
    }
  }

  private load(expense: Expense) {
    const byMember = new Map(expense.shares.map((s) => [s.memberId, s]));
    this.form.patchValue({
      description: expense.description,
      amount: toMajor(expense.originalMinor, expense.originalCurrency),
      currency: expense.originalCurrency,
      rate: expense.originalCurrency === this.groupCurrency ? null : expense.rate,
      date: expense.date,
      category: expense.category,
      paidByMemberId: expense.paidByMemberId,
      splitType: expense.splitType,
    }, { emitEvent: false });
    for (const part of this.parts.controls) {
      const share = byMember.get(part.controls.memberId.value);
      part.patchValue({ included: !!share, value: share && expense.splitType !== 'equal' ? share.value : null }, { emitEvent: false });
    }
    this.form.controls.rate.markAsDirty();
    this.loadedRateFor = expense.originalCurrency;
    this.form.updateValueAndValidity();
  }

  protected async save() {
    this.form.markAllAsTouched();
    this.error.set(null);
    const v = this.form.getRawValue();
    if (!v.description.trim()) return this.error.set('Say what the expense was for.');
    if (!v.amount || v.amount <= 0 || this.amountError()) return this.error.set(this.amountError() ?? 'Enter an amount above zero.');
    if (this.foreign() && (!v.rate || v.rate <= 0)) return this.error.set('Enter the exchange rate.');
    if (!this.preview().valid) return this.error.set(this.preview().message ?? 'Check the split.');

    const body: SaveExpense = {
      description: v.description.trim(),
      category: v.category,
      date: v.date,
      paidByMemberId: v.paidByMemberId,
      amount: v.amount,
      currency: v.currency,
      rate: this.foreign() ? v.rate : null,
      splitType: v.splitType,
      split: v.parts.filter((p) => p.included).map((p) => ({
        memberId: p.memberId,
        value: v.splitType === 'equal' ? 1 : (p.value ?? (v.splitType === 'shares' ? 1 : 0)),
      })),
    };

    this.busy.set(true);
    try {
      if (this.data.expense) {
        await this.data.store.editExpense(this.data.expense.id, body, this.eTag);
      } else {
        await this.data.store.addExpense(body, this.idempotencyKey);
      }
      this.dialog.close('saved');
    } catch (error) {
      const problem = problemOf(error);
      if (problem.status === 412 && problem.latest) {
        this.eTag = problem.latest.eTag;
        this.load(problem.latest);
        this.notice.set('Someone changed this expense while you had it open. This is their version; make your change again and save.');
      } else {
        this.error.set(problem.errors ? Object.values(problem.errors).flat()[0] : (problem.detail ?? problem.title ?? 'Something went wrong.'));
      }
      // A refused request is stored under its key; a corrected one needs a new key. A dropped connection keeps it.
      if (problem.status && problem.status < 500) {
        this.idempotencyKey = newKey();
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove() {
    if (!this.data.expense) return;
    this.busy.set(true);
    try {
      await this.data.store.deleteExpense(this.data.expense.id);
      this.dialog.close('deleted');
    } catch (error) {
      this.error.set(problemOf(error).title ?? 'Could not delete it.');
    } finally {
      this.busy.set(false);
    }
  }
}
