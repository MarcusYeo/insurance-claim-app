import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSidenavModule } from '@angular/material/sidenav';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from '../core/auth.service';
import { initials } from '../core/format';
import { UserRole } from '../core/models';

interface NavItem {
  label: string;
  icon: string;
  path: string;
  hint?: string;
}

const NAV_BY_ROLE: Record<UserRole, NavItem[]> = {
  CUSTOMER: [
    { label: 'Dashboard', icon: 'space_dashboard', path: '/customer/dashboard' },
    { label: 'My policies', icon: 'policy', path: '/customer/policies' },
    { label: 'Submit a claim', icon: 'add_circle', path: '/customer/claims/new' },
    { label: 'My claims', icon: 'receipt_long', path: '/customer/claims' },
    { label: 'My profile', icon: 'person', path: '/customer/profile' },
  ],
  CLAIMS_OFFICER: [
    { label: 'Dashboard', icon: 'space_dashboard', path: '/officer/dashboard' },
    { label: 'Incoming queue', icon: 'inbox', path: '/officer/queue' },
    { label: 'My assigned claims', icon: 'assignment', path: '/officer/assigned' },
  ],
  CLAIMS_MANAGER: [
    { label: 'Dashboard', icon: 'space_dashboard', path: '/manager/dashboard' },
    { label: 'All claims', icon: 'receipt_long', path: '/manager/claims' },
    { label: 'Assignment', icon: 'assignment_ind', path: '/manager/assignment' },
    { label: 'Team workload', icon: 'groups', path: '/manager/workload' },
    { label: 'Staff performance', icon: 'monitoring', path: '/manager/performance' },
    { label: 'Liability exposure', icon: 'account_balance', path: '/manager/exposure' },
    { label: 'Claims analytics', icon: 'insights', path: '/manager/analytics' },
    { label: 'Exposure history', icon: 'history', path: '/manager/exposure-history' },
  ],
};

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatSidenavModule, MatIconModule, MatButtonModule],
  template: `
    <mat-sidenav-container class="app-frame">
      <mat-sidenav
        class="app-sidenav"
        [mode]="sidenavMode()"
        [opened]="opened()"
        (openedChange)="opened.set($event)"
      >
        <div class="brand">
          <div class="brand-mark"><span></span></div>
          <div>
            <div class="brand-name">CHUBB</div>
            <div class="brand-sub">APAC Claims</div>
          </div>
        </div>

        <div class="nav-section-label">{{ portalLabel() }}</div>
        <nav class="nav-list">
          @for (item of navItems(); track item.path) {
            <a
              class="nav-item"
              [routerLink]="item.path"
              routerLinkActive="active"
              [routerLinkActiveOptions]="{ exact: true }"
              (click)="onNavigate()"
            >
              <mat-icon>{{ item.icon }}</mat-icon>
              <span>{{ item.label }}</span>
            </a>
          }
        </nav>

        <div class="sidenav-footer">
          <div class="sidenav-user">
            <div class="avatar">{{ userInitials() }}</div>
            <div class="sidenav-user-text">
              <div class="sidenav-user-name">{{ user()?.fullName }}</div>
              <div class="sidenav-user-role">{{ roleLabel() }}</div>
            </div>
          </div>
          <button mat-icon-button type="button" class="sidenav-logout" title="Sign out" (click)="logout()">
            <mat-icon>logout</mat-icon>
          </button>
        </div>
      </mat-sidenav>

      <mat-sidenav-content class="app-content">
        <header class="topbar">
          @if (isMobile()) {
            <button mat-icon-button type="button" class="menu-button" aria-label="Open navigation" (click)="opened.set(true)">
              <mat-icon>menu</mat-icon>
            </button>
          }
          <div class="topbar-context">
            <span class="topbar-company">Chubb APAC</span>
            <span class="topbar-separator">/</span>
            <span class="topbar-page">{{ portalLabel() }}</span>
          </div>
          <div class="topbar-right">
            <span class="topbar-role-pill">{{ roleLabel() }}</span>
            <span class="topbar-user">{{ user()?.fullName }}</span>
            <button mat-stroked-button type="button" class="logout-button" (click)="logout()">
              <mat-icon>logout</mat-icon>
              Sign out
            </button>
          </div>
        </header>
        <main class="page-container">
          <router-outlet />
        </main>
      </mat-sidenav-content>
    </mat-sidenav-container>
  `,
})
export class ShellComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly breakpoint = inject(BreakpointObserver);

  readonly user = this.auth.user;
  readonly isMobile = toSignal(
    this.breakpoint.observe('(max-width: 960px)').pipe(map((result) => result.matches)),
    { initialValue: false }
  );
  readonly opened = signal(true);
  readonly sidenavMode = computed<'over' | 'side'>(() => (this.isMobile() ? 'over' : 'side'));
  readonly userInitials = computed(() => initials(this.user()?.fullName));
  readonly roleLabel = computed(() => {
    switch (this.user()?.role) {
      case 'CUSTOMER':
        return 'Customer';
      case 'CLAIMS_OFFICER':
        return 'Claims Officer';
      case 'CLAIMS_MANAGER':
        return 'Claims Manager';
      default:
        return 'User';
    }
  });
  readonly portalLabel = computed(() => `${this.roleLabel()} portal`);
  readonly navItems = computed<NavItem[]>(() => {
    const role = this.user()?.role;
    return role ? NAV_BY_ROLE[role] : [];
  });

  constructor() {
    effect(() => {
      this.opened.set(!this.isMobile());
    });
  }

  onNavigate(): void {
    if (this.isMobile()) {
      this.opened.set(false);
    }
  }

  logout(): void {
    this.auth.logout();
    this.router.navigate(['/login']);
  }
}
