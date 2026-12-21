import { Routes } from '@angular/router';
import { ShellComponent } from '../../shared/shell.component';

export const CUSTOMER_ROUTES: Routes = [
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        title: 'Customer dashboard · Chubb APAC Claims',
        loadComponent: () => import('./customer-dashboard.component').then((m) => m.CustomerDashboardComponent),
      },
      {
        path: 'profile',
        title: 'My profile · Chubb APAC Claims',
        loadComponent: () => import('./customer-profile.component').then((m) => m.CustomerProfileComponent),
      },
      {
        path: 'policies',
        title: 'My policies · Chubb APAC Claims',
        loadComponent: () => import('./customer-policies.component').then((m) => m.CustomerPoliciesComponent),
      },
      {
        path: 'claims',
        title: 'My claims · Chubb APAC Claims',
        loadComponent: () => import('./customer-claims.component').then((m) => m.CustomerClaimsComponent),
      },
      {
        path: 'claims/new',
        title: 'Submit a claim · Chubb APAC Claims',
        loadComponent: () => import('./customer-claim-new.component').then((m) => m.CustomerClaimNewComponent),
      },
      {
        path: 'claims/:id',
        title: 'Claim details · Chubb APAC Claims',
        loadComponent: () => import('./customer-claim-detail.component').then((m) => m.CustomerClaimDetailComponent),
      },
    ],
  },
];
