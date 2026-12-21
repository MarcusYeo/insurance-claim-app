import { Routes } from '@angular/router';
import { ShellComponent } from '../../shared/shell.component';

export const MANAGER_ROUTES: Routes = [
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        title: 'Management dashboard · Chubb APAC Claims',
        loadComponent: () => import('./manager-dashboard.component').then((m) => m.ManagerDashboardComponent),
      },
      {
        path: 'claims',
        title: 'All claims · Chubb APAC Claims',
        loadComponent: () => import('./manager-claims.component').then((m) => m.ManagerClaimsComponent),
      },
      {
        path: 'claims/:id',
        title: 'Claim oversight · Chubb APAC Claims',
        loadComponent: () => import('../../shared/claim-workspace.component').then((m) => m.ClaimWorkspaceComponent),
      },
      {
        path: 'assignment',
        title: 'Claims assignment · Chubb APAC Claims',
        loadComponent: () => import('./manager-assignment.component').then((m) => m.ManagerAssignmentComponent),
      },
      {
        path: 'workload',
        title: 'Team workload · Chubb APAC Claims',
        loadComponent: () => import('./manager-workload.component').then((m) => m.ManagerWorkloadComponent),
      },
      {
        path: 'performance',
        title: 'Staff performance · Chubb APAC Claims',
        loadComponent: () => import('./manager-performance.component').then((m) => m.ManagerPerformanceComponent),
      },
      {
        path: 'exposure',
        title: 'Outstanding liability exposure · Chubb APAC Claims',
        loadComponent: () => import('./manager-exposure.component').then((m) => m.ManagerExposureComponent),
      },
      {
        path: 'analytics',
        title: 'Claims analytics · Chubb APAC Claims',
        loadComponent: () => import('./manager-analytics.component').then((m) => m.ManagerAnalyticsComponent),
      },
      {
        path: 'exposure-history',
        title: 'Exposure history · Chubb APAC Claims',
        loadComponent: () => import('./manager-exposure-history.component').then((m) => m.ManagerExposureHistoryComponent),
      },
    ],
  },
];
