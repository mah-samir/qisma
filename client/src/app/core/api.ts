import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Expense, Group, Invite, InvitePreview, Problem, RateQuote, SaveExpense, Session, Settlement,
} from './models';

/** Writes go through here; reads use httpResource in the stores and pages. */
@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  session() {
    return firstValueFrom(this.http.get<Session>('/api/auth/session'));
  }
  register(body: { email: string; password: string; displayName: string }) {
    return firstValueFrom(this.http.post<Session>('/api/auth/register', body));
  }
  login(body: { email: string; password: string }) {
    return firstValueFrom(this.http.post<Session>('/api/auth/login', body));
  }
  logout() {
    return firstValueFrom(this.http.post<void>('/api/auth/logout', null));
  }
  startDemo() {
    return firstValueFrom(this.http.post<Session>('/api/demo', null));
  }

  createGroup(body: { name: string; currencyCode: string; members: string[] }) {
    return firstValueFrom(this.http.post<Group>('/api/groups', body));
  }
  addMember(groupId: string, displayName: string) {
    return firstValueFrom(this.http.post<Group>(`/api/groups/${groupId}/members`, { displayName }));
  }
  createInvite(groupId: string, memberId: string | null) {
    return firstValueFrom(this.http.post<Invite>(`/api/groups/${groupId}/invites`, { memberId }));
  }
  previewInvite(token: string) {
    return firstValueFrom(this.http.get<InvitePreview>(`/api/invites/${encodeURIComponent(token)}`));
  }
  acceptInvite(token: string) {
    return firstValueFrom(this.http.post<{ groupId: string; alreadyMember: boolean }>(
      `/api/invites/${encodeURIComponent(token)}/accept`, null));
  }

  /** The key is created once per form submission, so a retry after a dropped connection can't add it twice. */
  addExpense(groupId: string, body: SaveExpense, idempotencyKey: string) {
    return firstValueFrom(this.http.post<Expense>(`/api/groups/${groupId}/expenses`, body, {
      headers: new HttpHeaders({ 'Idempotency-Key': idempotencyKey }),
    }));
  }
  editExpense(groupId: string, expenseId: string, body: SaveExpense, eTag: string) {
    return firstValueFrom(this.http.put<Expense>(`/api/groups/${groupId}/expenses/${expenseId}`, body, {
      headers: new HttpHeaders({ 'If-Match': eTag }),
    }));
  }
  deleteExpense(groupId: string, expenseId: string) {
    return firstValueFrom(this.http.delete<void>(`/api/groups/${groupId}/expenses/${expenseId}`));
  }
  restoreExpense(groupId: string, expenseId: string) {
    return firstValueFrom(this.http.post<Expense>(`/api/groups/${groupId}/expenses/${expenseId}/restore`, null));
  }
  recordSettlement(groupId: string, body: { fromMemberId: string; toMemberId: string; amount: number; date: string; note: string | null }, idempotencyKey: string) {
    return firstValueFrom(this.http.post<Settlement>(`/api/groups/${groupId}/settlements`, body, {
      headers: new HttpHeaders({ 'Idempotency-Key': idempotencyKey }),
    }));
  }
  rate(from: string, to: string) {
    return firstValueFrom(this.http.get<RateQuote>(`/api/rates?from=${from}&to=${to}`));
  }
}

/** Turns any failed call into something a person can read. */
export function problemOf(error: unknown): Problem {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return { status: 0, title: "Couldn't reach Qisma. Check your connection and try again." };
    }
    const body = error.error as Problem | null;
    if (body && typeof body === 'object') {
      return { ...body, status: error.status };
    }
    return { status: error.status, title: error.statusText || 'Something went wrong.' };
  }
  return { title: 'Something went wrong.' };
}

export function messageOf(error: unknown): string {
  const problem = problemOf(error);
  const fieldErrors = problem.errors ? Object.values(problem.errors).flat() : [];
  return fieldErrors[0] ?? problem.detail ?? problem.title ?? 'Something went wrong.';
}

export function newKey(): string {
  return crypto.randomUUID();
}

export function today(): string {
  const now = new Date();
  const local = new Date(now.getTime() - now.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 10);
}
