import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Group, Member } from '../../core/models';
import { ExpenseDialog } from './expense.dialog';

const members: Member[] = [
  { id: 'm1', displayName: 'Sara', role: 'owner', isPlaceholder: false, isMe: true, removed: false },
  { id: 'm2', displayName: 'Omar', role: 'member', isPlaceholder: true, isMe: false, removed: false },
  { id: 'm3', displayName: 'Laila', role: 'member', isPlaceholder: true, isMe: false, removed: false },
];
const group: Group = { id: 'g1', name: 'Trip', currencyCode: 'EGP', archived: false, myMemberId: 'm1', myRole: 'owner', members };

const plain = (text: string) => text.replace(/\s+/g, ' ').trim();

function setup() {
  const store = {
    group: signal(group),
    groupId: signal('g1'),
    currency: signal('EGP'),
    activeMembers: signal(members),
    addExpense: vi.fn().mockResolvedValue({}),
    editExpense: vi.fn(),
    deleteExpense: vi.fn(),
  };
  const close = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: DIALOG_DATA, useValue: { store } },
      { provide: DialogRef, useValue: { close } },
    ],
  });
  const fixture = TestBed.createComponent(ExpenseDialog);
  fixture.detectChanges();
  const element: HTMLElement = fixture.nativeElement;
  const type = async (selector: string, value: string) => {
    const input = element.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
  };
  return { fixture, element, store, close, type };
}

describe('ExpenseDialog', () => {
  beforeEach(() => TestBed.resetTestingModule());

  it('previews an equal split to the piastre', async () => {
    const { element, type } = setup();
    await type('#amount', '100');
    const shares = [...element.querySelectorAll('li span.w-28')].map((s) => plain(s.textContent!));
    expect(shares).toEqual(['EGP 33.34', 'EGP 33.33', 'EGP 33.33']);
  });

  it('shows the amount still to assign for an exact split, live', async () => {
    const { element, fixture, type } = setup();
    await type('#amount', '300');
    element.querySelectorAll<HTMLInputElement>('input[type="radio"]')[1].click();
    await fixture.whenStable();
    const values = element.querySelectorAll<HTMLInputElement>('li input[type="number"]');
    values[0].value = '100';
    values[0].dispatchEvent(new Event('input'));
    values[1].value = '150';
    values[1].dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(plain(element.querySelector('[role="status"]')!.textContent!)).toBe('EGP 50.00 left to assign');
  });

  it('sends the split with an idempotency key and closes', async () => {
    const { element, fixture, store, close, type } = setup();
    await type('#description', 'Taxi');
    await type('#amount', '90');
    element.querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    expect(store.addExpense).toHaveBeenCalledOnce();
    const [body, key] = store.addExpense.mock.calls[0];
    expect(body).toMatchObject({ description: 'Taxi', amount: 90, currency: 'EGP', splitType: 'equal', rate: null });
    expect(body.split.map((p: { memberId: string }) => p.memberId)).toEqual(['m1', 'm2', 'm3']);
    expect(key).toMatch(/^[0-9a-f-]{36}$/);
    expect(close).toHaveBeenCalledWith('saved');
  });

  it("suggests the day's rate for a foreign currency", async () => {
    const { element, fixture } = setup();
    const http = TestBed.inject(HttpTestingController);
    const currency = element.querySelector<HTMLSelectElement>('#currency')!;
    currency.value = 'USD';
    currency.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    http.expectOne('/api/rates?from=USD&to=EGP').flush({ from: 'USD', to: 'EGP', rate: 48.25, asOf: '2026-12-11T00:00:00Z', source: 'live' });
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
    expect(element.querySelector<HTMLInputElement>('#rate')!.value).toBe('48.25');
    expect(element.textContent).toContain("Today's rate");
  });
});
