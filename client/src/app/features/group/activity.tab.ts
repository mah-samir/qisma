import { DatePipe } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivityEntry } from '../../core/models';
import { formatMoney } from '../../core/money';
import { GroupStore } from './group.store';

@Component({
  selector: 'app-activity-tab',
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (entries().length === 0 && activity.isLoading()) {
      <p class="text-ink/60">Loading…</p>
    } @else {
      <ol class="card divide-y divide-black/5 p-0">
        @for (entry of entries(); track entry.id) {
          <li class="flex gap-3 px-5 py-3">
            <span class="text-xl" aria-hidden="true">{{ icon(entry.kind) }}</span>
            <div>
              <p class="text-sm">{{ describe(entry) }}</p>
              <p class="text-xs text-ink/50"><time [attr.datetime]="entry.at">{{ entry.at | date: 'medium' }}</time></p>
            </div>
          </li>
        }
      </ol>
      @if (hasMore()) {
        <button type="button" class="btn-outline mt-4" (click)="loadMore()" [disabled]="activity.isLoading()">Show older</button>
      }
    }
  `,
})
export class ActivityTab {
  private readonly store = inject(GroupStore);
  private static readonly pageSize = 30;
  private readonly before = signal<number | null>(null);
  private readonly loaded = signal<ActivityEntry[]>([]);

  protected readonly activity = httpResource<ActivityEntry[]>(() => {
    const id = this.store.groupId();
    if (!id) return undefined;
    const before = this.before();
    return `/api/groups/${id}/activity?take=${ActivityTab.pageSize}${before ? `&before=${before}` : ''}`;
  });

  protected readonly entries = computed(() => [...this.loaded(), ...(this.activity.hasValue() ? this.activity.value() : [])]);
  protected readonly hasMore = computed(() => this.activity.hasValue() && this.activity.value().length === ActivityTab.pageSize);

  protected loadMore() {
    const current = this.entries();
    this.loaded.set(current);
    this.before.set(current[current.length - 1].id);
  }

  protected icon(kind: string) {
    if (kind.startsWith('expense')) return kind === 'expense.deleted' ? '🗑️' : '🧾';
    if (kind.startsWith('settlement')) return '💸';
    if (kind.startsWith('member')) return '👋';
    return '📁';
  }

  protected describe(entry: ActivityEntry): string {
    const d = entry.data as Record<string, string | number | undefined>;
    const who = entry.actorName;
    const money = (minor: unknown, currency?: unknown) =>
      formatMoney(Number(minor ?? 0), String(currency ?? this.store.currency()));
    switch (entry.kind) {
      case 'expense.added':
        return `${who} added “${d['description']}”: ${money(d['amountMinor'])}`;
      case 'expense.edited':
        return `${who} edited “${d['description']}”: ${money(d['amountMinor'])}`;
      case 'expense.deleted':
        return `${who} deleted “${d['description']}”`;
      case 'expense.restored':
        return `${who} restored “${d['description']}”`;
      case 'settlement.recorded':
        return `${who} recorded that ${d['from']} paid ${d['to']} ${money(d['amountMinor'])}`;
      case 'settlement.deleted':
        return `${who} removed a payment from ${d['from']} to ${d['to']}`;
      case 'member.added':
        return `${who} added ${d['member']}`;
      case 'member.joined':
        return `${d['user']} joined as ${d['member']}`;
      case 'member.removed':
        return `${who} removed ${d['member']}`;
      case 'group.created':
        return `${who} created the group`;
      case 'group.updated':
        return `${who} renamed the group to “${d['name']}”`;
      default:
        return `${who} made a change`;
    }
  }
}
