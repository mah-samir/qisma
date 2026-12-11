import { Dialog } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { Transfer } from '../../core/models';
import { Online } from '../../core/online';
import { MoneyPipe } from '../../shared/money.pipe';
import { GroupStore } from './group.store';
import { PaymentDialog, PaymentDialogData } from './payment.dialog';

@Component({
  selector: 'app-balances-tab',
  imports: [MoneyPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.balances(); as balances) {
      <div class="grid gap-6 md:grid-cols-2">
        <section aria-labelledby="balances-title">
          <h2 id="balances-title" class="mb-3 font-semibold">Balances</h2>
          <ul class="card space-y-3">
            @for (row of balances.members; track row.memberId) {
              <li>
                <div class="flex items-center justify-between text-sm">
                  <span class="font-medium">{{ store.nameOf()(row.memberId) }}</span>
                  <span class="font-semibold tabular-nums" [class.text-owed]="row.netMinor > 0" [class.text-owe]="row.netMinor < 0">
                    {{ row.netMinor | money: balances.currencyCode : true }}
                  </span>
                </div>
                <div class="mt-1 flex h-2 overflow-hidden rounded-full bg-black/5" aria-hidden="true">
                  <div class="w-1/2">
                    @if (row.netMinor < 0) {
                      <div class="ml-auto h-full rounded-l-full bg-owe/70" [style.width.%]="barWidth(row.netMinor)"></div>
                    }
                  </div>
                  <div class="w-1/2">
                    @if (row.netMinor > 0) {
                      <div class="h-full rounded-r-full bg-owed/70" [style.width.%]="barWidth(row.netMinor)"></div>
                    }
                  </div>
                </div>
                <p class="mt-1 text-xs text-ink/50">
                  Paid {{ row.paidMinor | money: balances.currencyCode }} · share {{ row.shareMinor | money: balances.currencyCode }}
                </p>
              </li>
            }
          </ul>
        </section>

        <section aria-labelledby="settle-title">
          <div class="mb-3 flex items-center justify-between">
            <h2 id="settle-title" class="font-semibold">Settle up</h2>
            <button type="button" class="btn-ghost text-brand-700" (click)="record()" [disabled]="!canWrite()">Record a payment</button>
          </div>
          @if (balances.allSettled) {
            <div class="card text-center">
              <p class="text-2xl" aria-hidden="true">🎉</p>
              <p class="font-semibold">Everyone is settled up.</p>
            </div>
          } @else {
            <p class="mb-3 text-sm text-ink/70">
              The fewest payments that clear every balance ({{ balances.settleUp.length }} instead of up to {{ worstCase() }}).
            </p>
            <ul class="card divide-y divide-black/5 p-0">
              @for (transfer of balances.settleUp; track transfer.fromMemberId + transfer.toMemberId) {
                <li class="flex items-center justify-between gap-3 px-5 py-3">
                  <span class="text-sm">
                    <strong>{{ store.nameOf()(transfer.fromMemberId) }}</strong> pays <strong>{{ store.nameOf()(transfer.toMemberId) }}</strong>
                  </span>
                  <span class="flex items-center gap-3">
                    <span class="font-semibold tabular-nums">{{ transfer.amountMinor | money: balances.currencyCode }}</span>
                    <button type="button" class="btn-outline px-3 py-1" (click)="record(transfer)" [disabled]="!canWrite()">Mark paid</button>
                  </span>
                </li>
              }
            </ul>
          }
        </section>
      </div>
    } @else if (store.balancesResource.error()) {
      <p class="text-owe" role="alert">Couldn't load balances. <button class="underline" (click)="store.balancesResource.reload()">Try again</button></p>
    } @else {
      <p class="text-ink/60">Loading…</p>
    }
  `,
})
export class BalancesTab {
  protected readonly store = inject(GroupStore);
  private readonly dialog = inject(Dialog);
  private readonly online = inject(Online);

  protected readonly canWrite = computed(() => this.online.online() && !this.store.group()?.archived);
  private readonly largest = computed(() => Math.max(1, ...(this.store.balances()?.members.map((m) => Math.abs(m.netMinor)) ?? [1])));
  protected readonly worstCase = computed(() => {
    const nonZero = this.store.balances()?.members.filter((m) => m.netMinor !== 0).length ?? 0;
    const owing = this.store.balances()?.members.filter((m) => m.netMinor < 0).length ?? 0;
    return Math.max(owing * (nonZero - owing), nonZero - 1);
  });

  protected barWidth(net: number) {
    return (Math.abs(net) / this.largest()) * 100;
  }

  protected record(transfer?: Transfer) {
    this.dialog.open<boolean, PaymentDialogData>(PaymentDialog, {
      data: { store: this.store, fromMemberId: transfer?.fromMemberId, toMemberId: transfer?.toMemberId, amountMinor: transfer?.amountMinor },
      ariaLabelledBy: 'payment-title',
    });
  }
}
