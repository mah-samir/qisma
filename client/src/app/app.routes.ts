import { Routes } from '@angular/router';
import { signedInGuard, signedOutGuard } from './core/guards';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [signedOutGuard],
    loadComponent: () => import('./features/home/home.page').then((m) => m.HomePage),
    title: 'Qisma · split shared expenses',
  },
  {
    path: 'login',
    canActivate: [signedOutGuard],
    loadComponent: () => import('./features/auth/login.page').then((m) => m.LoginPage),
    title: 'Sign in · Qisma',
  },
  {
    path: 'register',
    canActivate: [signedOutGuard],
    loadComponent: () => import('./features/auth/register.page').then((m) => m.RegisterPage),
    title: 'Create an account · Qisma',
  },
  {
    path: 'join/:token',
    loadComponent: () => import('./features/join/join.page').then((m) => m.JoinPage),
    title: 'Join a group · Qisma',
  },
  {
    path: 'groups',
    canActivate: [signedInGuard],
    loadComponent: () => import('./features/groups/groups.page').then((m) => m.GroupsPage),
    title: 'Your groups · Qisma',
  },
  {
    path: 'groups/:groupId',
    canActivate: [signedInGuard],
    loadComponent: () => import('./features/group/group.page').then((m) => m.GroupPage),
    loadChildren: () => import('./features/group/group.routes').then((m) => m.groupRoutes),
  },
  { path: '**', redirectTo: '' },
];
