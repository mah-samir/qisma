import { Routes } from '@angular/router';

export const groupRoutes: Routes = [
  { path: '', loadComponent: () => import('./expenses.tab').then((m) => m.ExpensesTab), title: 'Expenses · Qisma' },
  { path: 'balances', loadComponent: () => import('./balances.tab').then((m) => m.BalancesTab), title: 'Balances · Qisma' },
  { path: 'activity', loadComponent: () => import('./activity.tab').then((m) => m.ActivityTab), title: 'Activity · Qisma' },
  { path: 'dashboard', loadComponent: () => import('./dashboard.tab').then((m) => m.DashboardTab), title: 'Dashboard · Qisma' },
];
