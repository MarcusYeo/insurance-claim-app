import { Routes } from '@angular/router';
import { guestGuard, roleGuard } from './core/role.guard';

export const routes: Routes = [
  {
    path: 'login',
    title: 'Sign in · Chubb APAC Claims',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/login/login.component').then((m) => m.LoginComponent),
  },
  {
    path: 'customer',
    canActivate: [roleGuard(['CUSTOMER'])],
    loadChildren: () => import('./features/customer/customer.routes').then((m) => m.CUSTOMER_ROUTES),
  },
  {
    path: 'officer',
    canActivate: [roleGuard(['CLAIMS_OFFICER'])],
    loadChildren: () => import('./features/officer/officer.routes').then((m) => m.OFFICER_ROUTES),
  },
  {
    path: 'manager',
    canActivate: [roleGuard(['CLAIMS_MANAGER'])],
    loadChildren: () => import('./features/manager/manager.routes').then((m) => m.MANAGER_ROUTES),
  },
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: '**', redirectTo: 'login' },
];
