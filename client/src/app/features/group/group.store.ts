import { httpResource } from '@angular/common/http';
import { computed, inject } from '@angular/core';
import { patchState, signalStore, withComputed, withMethods, withProps, withState } from '@ngrx/signals';
import { Api } from '../../core/api';
import { Balances, ExpensePage, Group, SaveExpense } from '../../core/models';

interface GroupState {
  groupId: string | null;
}

/**
 * Everything one group's screens share: the group, its expenses and its balances. Reads are httpResources keyed
 * on the group id; every write reloads what it changes, so balances never drift from the server's.
 */
export const GroupStore = signalStore(
  withState<GroupState>({ groupId: null }),
  withProps(({ groupId }) => ({
    groupResource: httpResource<Group>(() => (groupId() ? `/api/groups/${groupId()}` : undefined)),
    expensesResource: httpResource<ExpensePage>(() =>
      groupId() ? `/api/groups/${groupId()}/expenses?pageSize=200` : undefined),
    balancesResource: httpResource<Balances>(() => (groupId() ? `/api/groups/${groupId()}/balances` : undefined)),
  })),
  withComputed(({ groupResource, expensesResource, balancesResource }) => ({
    group: computed(() => (groupResource.hasValue() ? groupResource.value() : null)),
    expenses: computed(() => (expensesResource.hasValue() ? expensesResource.value().items : [])),
    balances: computed(() => (balancesResource.hasValue() ? balancesResource.value() : null)),
    members: computed(() => (groupResource.hasValue() ? groupResource.value().members : [])),
    activeMembers: computed(() => (groupResource.hasValue() ? groupResource.value().members.filter((m) => !m.removed) : [])),
    isOwner: computed(() => groupResource.hasValue() && groupResource.value().myRole === 'owner'),
    currency: computed(() => (groupResource.hasValue() ? groupResource.value().currencyCode : 'EGP')),
  })),
  withComputed(({ members, balances }) => ({
    nameOf: computed(() => {
      const names = new Map(members().map((m) => [m.id, m.isMe ? 'You' : m.displayName]));
      return (id: string) => names.get(id) ?? 'Someone';
    }),
    myBalance: computed(() => balances()?.members.find((b) => members().find((m) => m.isMe)?.id === b.memberId)?.netMinor ?? 0),
  })),
  withMethods((store, api = inject(Api)) => {
    const refresh = () => {
      store.expensesResource.reload();
      store.balancesResource.reload();
    };
    return {
      open(groupId: string) {
        patchState(store, { groupId });
      },
      refresh,
      reloadGroup() {
        store.groupResource.reload();
      },
      async addExpense(body: SaveExpense, key: string) {
        const expense = await api.addExpense(store.groupId()!, body, key);
        refresh();
        return expense;
      },
      async editExpense(id: string, body: SaveExpense, eTag: string) {
        const expense = await api.editExpense(store.groupId()!, id, body, eTag);
        refresh();
        return expense;
      },
      async deleteExpense(id: string) {
        await api.deleteExpense(store.groupId()!, id);
        refresh();
      },
      async restoreExpense(id: string) {
        await api.restoreExpense(store.groupId()!, id);
        refresh();
      },
      async recordPayment(fromMemberId: string, toMemberId: string, amount: number, date: string, note: string | null, key: string) {
        await api.recordSettlement(store.groupId()!, { fromMemberId, toMemberId, amount, date, note }, key);
        refresh();
      },
      async addMember(displayName: string) {
        await api.addMember(store.groupId()!, displayName);
        store.groupResource.reload();
        store.balancesResource.reload();
      },
    };
  }),
);

export type GroupStore = InstanceType<typeof GroupStore>;
