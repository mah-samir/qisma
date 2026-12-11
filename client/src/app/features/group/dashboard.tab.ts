import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ChartConfiguration } from 'chart.js';
import { BaseChartDirective, provideCharts, withDefaultRegisterables } from 'ng2-charts';
import { categoryOf, Dashboard } from '../../core/models';
import { formatMoney, minorDigits, toMajor } from '../../core/money';
import { MoneyPipe } from '../../shared/money.pipe';
import { GroupStore } from './group.store';

const PALETTE = ['#1f9d7a', '#f2b33d', '#3b82f6', '#e76f51', '#8b5cf6', '#14b8a6', '#f472b6', '#84cc16', '#64748b', '#a16207'];

@Component({
  selector: 'app-dashboard-tab',
  imports: [BaseChartDirective, MoneyPipe],
  // Chart.js is only loaded with this tab, not with the rest of the app.
  providers: [provideCharts(withDefaultRegisterables())],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (dashboard.hasValue()) {
      @let d = dashboard.value();
      @if (d.expenseCount === 0) {
        <div class="card text-center"><p class="font-semibold">Nothing to chart yet</p></div>
      } @else {
        <div class="grid gap-4 sm:grid-cols-2">
          <div class="card">
            <p class="text-sm text-ink/60">Total spent</p>
            <p class="text-3xl font-bold tabular-nums">{{ d.totalMinor | money: d.currencyCode }}</p>
            <p class="text-sm text-ink/60">across {{ d.expenseCount }} expenses</p>
          </div>
          <div class="card">
            <p class="text-sm text-ink/60">Each person's share</p>
            <ul class="mt-2 space-y-1 text-sm">
              @for (m of d.byMember; track m.memberId) {
                <li class="flex justify-between">
                  <span>{{ store.nameOf()(m.memberId) }}</span>
                  <span class="tabular-nums">{{ m.shareMinor | money: d.currencyCode }}</span>
                </li>
              }
            </ul>
          </div>
          <figure class="card">
            <figcaption class="mb-2 font-semibold">By category</figcaption>
            <canvas baseChart type="doughnut" [data]="byCategory()" [options]="doughnutOptions()"
                    role="img" [attr.aria-label]="categorySummary()"></canvas>
          </figure>
          <figure class="card">
            <figcaption class="mb-2 font-semibold">By month</figcaption>
            <canvas baseChart type="bar" [data]="byMonth()" [options]="barOptions()"
                    role="img" [attr.aria-label]="monthSummary()"></canvas>
          </figure>
        </div>
      }
    } @else if (dashboard.error()) {
      <p class="text-owe" role="alert">Couldn't load the dashboard.</p>
    } @else {
      <p class="text-ink/60">Loading…</p>
    }
  `,
})
export class DashboardTab {
  protected readonly store = inject(GroupStore);
  protected readonly dashboard = httpResource<Dashboard>(() =>
    this.store.groupId() ? `/api/groups/${this.store.groupId()}/dashboard` : undefined);

  private readonly data = computed(() => (this.dashboard.hasValue() ? this.dashboard.value() : null));
  private readonly currency = computed(() => this.data()?.currencyCode ?? 'EGP');

  protected readonly byCategory = computed<ChartConfiguration<'doughnut'>['data']>(() => {
    const rows = this.data()?.byCategory ?? [];
    return {
      labels: rows.map((r) => categoryOf(r.category).label),
      datasets: [{ data: rows.map((r) => toMajor(r.amountMinor, this.currency())), backgroundColor: PALETTE }],
    };
  });

  protected readonly byMonth = computed<ChartConfiguration<'bar'>['data']>(() => {
    const rows = this.data()?.byMonth ?? [];
    return {
      labels: rows.map((r) => new Date(`${r.month}-01T00:00:00`).toLocaleDateString(undefined, { month: 'short', year: 'numeric' })),
      datasets: [{ data: rows.map((r) => toMajor(r.amountMinor, this.currency())), backgroundColor: '#1f9d7a', borderRadius: 6 }],
    };
  });

  protected readonly doughnutOptions = computed<ChartConfiguration<'doughnut'>['options']>(() => ({
    plugins: {
      legend: { position: 'bottom' },
      tooltip: { callbacks: { label: (c) => `${c.label}: ${this.format(c.parsed)}` } },
    },
  }));

  protected readonly barOptions = computed<ChartConfiguration<'bar'>['options']>(() => ({
    plugins: { legend: { display: false }, tooltip: { callbacks: { label: (c) => this.format(c.parsed.y ?? 0) } } },
    scales: { y: { beginAtZero: true } },
  }));

  protected readonly categorySummary = computed(() =>
    (this.data()?.byCategory ?? []).map((r) => `${categoryOf(r.category).label} ${formatMoney(r.amountMinor, this.currency())}`).join(', '));
  protected readonly monthSummary = computed(() =>
    (this.data()?.byMonth ?? []).map((r) => `${r.month} ${formatMoney(r.amountMinor, this.currency())}`).join(', '));

  private format(major: number) {
    return formatMoney(Math.round(major * 10 ** minorDigits(this.currency())), this.currency());
  }
}
