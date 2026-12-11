// Mirrors the API's JSON. Money is always whole minor units (piastres, cents) plus a currency code.

export type SplitType = 'equal' | 'exact' | 'percentage' | 'shares';
export type MemberRole = 'owner' | 'member';

export interface User {
  id: string;
  email: string;
  displayName: string;
  isDemo: boolean;
}

export interface Session {
  user: User | null;
  googleEnabled: boolean;
}

export interface Member {
  id: string;
  displayName: string;
  role: MemberRole;
  isPlaceholder: boolean;
  isMe: boolean;
  removed: boolean;
}

export interface Group {
  id: string;
  name: string;
  currencyCode: string;
  archived: boolean;
  myMemberId: string;
  myRole: MemberRole;
  members: Member[];
}

export interface GroupSummary {
  id: string;
  name: string;
  currencyCode: string;
  archived: boolean;
  memberCount: number;
  myBalanceMinor: number;
  createdAt: string;
}

export interface Share {
  memberId: string;
  value: number;
  amountMinor: number;
}

export interface Expense {
  id: string;
  description: string;
  category: string;
  date: string;
  paidByMemberId: string;
  amountMinor: number;
  originalMinor: number;
  originalCurrency: string;
  rate: number;
  splitType: SplitType;
  shares: Share[];
  createdByUserId: string;
  createdAt: string;
  updatedAt: string;
  deleted: boolean;
  eTag: string;
}

export interface ExpensePage {
  items: Expense[];
  total: number;
}

export interface SaveExpense {
  description: string;
  category: string;
  date: string;
  paidByMemberId: string;
  amount: number;
  currency: string;
  rate: number | null;
  splitType: SplitType;
  split: { memberId: string; value: number }[];
}

export interface Balance {
  memberId: string;
  displayName: string;
  paidMinor: number;
  shareMinor: number;
  netMinor: number;
}

export interface Transfer {
  fromMemberId: string;
  toMemberId: string;
  amountMinor: number;
}

export interface Balances {
  currencyCode: string;
  members: Balance[];
  settleUp: Transfer[];
  allSettled: boolean;
}

export interface Settlement {
  id: string;
  fromMemberId: string;
  toMemberId: string;
  amountMinor: number;
  date: string;
  note: string | null;
}

export interface ActivityEntry {
  id: number;
  kind: string;
  actorName: string;
  at: string;
  data: Record<string, unknown>;
}

export interface Dashboard {
  currencyCode: string;
  totalMinor: number;
  expenseCount: number;
  byCategory: { category: string; amountMinor: number }[];
  byMonth: { month: string; amountMinor: number }[];
  byMember: { memberId: string; displayName: string; shareMinor: number; paidMinor: number }[];
}

export interface Invite {
  token: string;
  url: string;
  expiresAt: string;
  forMember: string | null;
}

export interface InvitePreview {
  groupId: string;
  groupName: string;
  invitedBy: string;
  placeholderName: string | null;
  memberCount: number;
  expiresAt: string;
}

export interface RateQuote {
  from: string;
  to: string;
  rate: number;
  asOf: string;
  source: 'live' | 'stored' | 'same';
}

/** RFC 9457 problem details as the API sends them, with Qisma's optional `code` and `errors`. */
export interface Problem {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  errors?: Record<string, string[]>;
  latest?: Expense;
}

export const CATEGORIES = [
  { id: 'food', label: 'Food & drink', icon: '🍽️' },
  { id: 'groceries', label: 'Groceries', icon: '🛒' },
  { id: 'transport', label: 'Transport', icon: '🚕' },
  { id: 'housing', label: 'Rent & housing', icon: '🏠' },
  { id: 'utilities', label: 'Bills', icon: '💡' },
  { id: 'entertainment', label: 'Fun', icon: '🎟️' },
  { id: 'travel', label: 'Travel', icon: '✈️' },
  { id: 'shopping', label: 'Shopping', icon: '🛍️' },
  { id: 'health', label: 'Health', icon: '💊' },
  { id: 'other', label: 'Other', icon: '📦' },
] as const;

export function categoryOf(id: string) {
  return CATEGORIES.find((c) => c.id === id) ?? CATEGORIES[CATEGORIES.length - 1];
}
