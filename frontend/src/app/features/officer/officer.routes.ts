import { Routes } from '@angular/router';
import { ShellComponent } from '../../shared/shell.component';

export const OFFICER_ROUTES: Routes = [
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        title: 'Claims officer dashboard · Chubb APAC Claims',
        loadComponent: () => import('./officer-dashboard.component').then((m) => m.OfficerDashboardComponent),
      },
      {
        path: 'queue',
        title: 'Incoming claims queue · Chubb APAC Claims',
        loadComponent: () => import('./officer-queue.component').then((m) => m.OfficerQueueComponent),
      },
      {
        path: 'assigned',
        title: 'My assigned claims · Chubb APAC Claims',
        loadComponent: () => import('./officer-assigned.component').then((m) => m.OfficerAssignedComponent),
      },
      {
        path: 'claims/:id',
        title: 'Claim workspace · Chubb APAC Claims',
        loadComponent: () => import('../../shared/claim-workspace.component').then((m) => m.ClaimWorkspaceComponent),
      },
    ],
  },
];
