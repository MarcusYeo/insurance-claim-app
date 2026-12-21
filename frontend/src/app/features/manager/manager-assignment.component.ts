import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDate,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import { ClaimSummary, Officer } from '../../core/models';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-manager-assignment',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatFormFieldModule, MatSelectModule, MatProgressSpinnerModule, MetricCardComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>Claims assignment</h1>
          <p>Assign new claims from the incoming queue and rebalance active caseloads across the team.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/workload"><mat-icon>groups</mat-icon>Team workload</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger" role="alert"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }
      @if (success()) {
        <div class="alert alert-success"><mat-icon>check_circle</mat-icon><span>{{ success() }}</span></div>
      }

      <div class="metric-grid metric-grid-3">
        @for (card of cards(); track card.label) {
          <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
        }
      </div>

      <section class="card">
        <div class="card-header">
          <div><h2>Incoming queue · unassigned</h2><p>New claims that have not yet been picked up or assigned.</p></div>
          <span class="count-badge">{{ unassigned().length }}</span>
        </div>
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading unassigned claims…</span></div>
        } @else if (unassigned().length === 0) {
          <div class="empty-state compact-empty"><div class="empty-icon"><mat-icon>inbox</mat-icon></div><h3>Nothing waiting</h3><p>Every new claim has an assigned owner.</p></div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr><th>Claim</th><th>Customer</th><th>Market / type</th><th class="text-right">Claimed</th><th>Priority</th><th>Submitted</th><th class="assign-col">Assign to</th><th></th></tr>
              </thead>
              <tbody>
                @for (claim of unassigned(); track claim.id) {
                  <tr>
                    <td><a class="table-link" [routerLink]="['/manager/claims', claim.id]">{{ claim.claimNumber }}</a><div class="cell-sub">{{ claim.policyNumber }}</div></td>
                    <td>{{ claim.customerName }}</td>
                    <td><span class="market-badge">{{ claim.market }}</span> {{ claimTypeLabel(claim.claimType) }}</td>
                    <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong>@if (claim.currency !== 'MYR') { <div class="cell-sub">{{ myr(claim.claimedAmountMyr) }}</div> }</td>
                    <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                    <td>{{ timeAgo(claim.createdAt) }}<div class="cell-sub">{{ formatDate(claim.createdAt) }}</div></td>
                    <td>
                      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="inline-select-field">
                        <mat-select [value]="selectedOfficer(claim.id)" (selectionChange)="setOfficer(claim.id, $event.value)" placeholder="Choose officer">
                          @for (officer of officers(); track officer.id) {
                            <mat-option [value]="officer.id">{{ officer.fullName }} · {{ officer.activeClaims }} active</mat-option>
                          }
                        </mat-select>
                      </mat-form-field>
                    </td>
                    <td class="text-right">
                      <button mat-flat-button color="primary" type="button" [disabled]="!selectedOfficer(claim.id) || busyId() === claim.id" (click)="assign(claim)">
                        @if (busyId() === claim.id) { <mat-spinner diameter="16"></mat-spinner> } @else { <mat-icon>assignment_ind</mat-icon> }
                        Assign
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </section>

      <section class="card">
        <div class="card-header">
          <div><h2>Active assignments</h2><p>Reassign an open claim to balance workload or expertise.</p></div>
          <span class="count-badge">{{ activeAssignments().length }}</span>
        </div>
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading active assignments…</span></div>
        } @else if (activeAssignments().length === 0) {
          <div class="empty-state compact-empty"><div class="empty-icon"><mat-icon>assignment_ind</mat-icon></div><h3>No active assignments</h3><p>Assign a claim from the incoming queue to get started.</p></div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr><th>Claim</th><th>Customer</th><th>Current officer</th><th>Status</th><th class="text-right">Claimed</th><th>Updated</th><th class="assign-col">Reassign to</th><th></th></tr>
              </thead>
              <tbody>
                @for (claim of activeAssignments(); track claim.id) {
                  <tr>
                    <td><a class="table-link" [routerLink]="['/manager/claims', claim.id]">{{ claim.claimNumber }}</a><div class="cell-sub">{{ claim.market }} · {{ claimTypeLabel(claim.claimType) }}</div></td>
                    <td>{{ claim.customerName }}</td>
                    <td><strong>{{ claim.assignedOfficerName }}</strong></td>
                    <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                    <td class="text-right"><strong>{{ myr(claim.claimedAmountMyr) }}</strong>@if (claim.currency !== 'MYR') { <div class="cell-sub">{{ money(claim.claimedAmount, claim.currency) }}</div> }</td>
                    <td>{{ timeAgo(claim.updatedAt) }}</td>
                    <td>
                      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="inline-select-field">
                        <mat-select [value]="selectedOfficer(claim.id)" (selectionChange)="setOfficer(claim.id, $event.value)" placeholder="Choose officer">
                          @for (officer of officers(); track officer.id) {
                            <mat-option [value]="officer.id" [disabled]="officer.id === claim.assignedOfficerId">{{ officer.fullName }} · {{ officer.activeClaims }} active</mat-option>
                          }
                        </mat-select>
                      </mat-form-field>
                    </td>
                    <td class="text-right">
                      <button mat-stroked-button type="button" [disabled]="!selectedOfficer(claim.id) || busyId() === claim.id" (click)="assign(claim)">
                        @if (busyId() === claim.id) { <mat-spinner diameter="16"></mat-spinner> } @else { <mat-icon>swap_horiz</mat-icon> }
                        Reassign
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </section>
    </div>
  `,
})
export class ManagerAssignmentComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly busyId = signal<string | null>(null);
  readonly officers = signal<(Officer & { activeClaims: number })[]>([]);
  readonly unassigned = signal<ClaimSummary[]>([]);
  readonly allClaims = signal<ClaimSummary[]>([]);
  readonly selected = signal<Record<string, string>>({});

  readonly activeAssignments = computed(() =>
    this.allClaims().filter((claim) => !['REJECTED', 'SETTLED'].includes(claim.status) && !!claim.assignedOfficerId)
  );

  readonly cards = computed(() => [
    { label: 'Unassigned new claims', value: this.unassigned().length, hint: 'Waiting for an owner', icon: 'inbox', tone: 'blue' },
    { label: 'Active assignments', value: this.activeAssignments().length, hint: 'Open claims with an officer', icon: 'assignment_ind', tone: 'amber' },
    { label: 'Active claims officers', value: this.officers().length, hint: 'Available for assignment', icon: 'badge', tone: 'teal' },
  ]);

  readonly claimTypeLabel = claimTypeLabel;
  readonly formatDate = formatDate;
  readonly money = money;
  readonly myr = myr;
  readonly priorityTone = priorityTone;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly timeAgo = timeAgo;
  readonly titleCase = titleCase;

  async ngOnInit(): Promise<void> {
    await this.reload();
  }

  selectedOfficer(claimId: string): string {
    return this.selected()[claimId] ?? '';
  }

  setOfficer(claimId: string, officerId: string): void {
    this.selected.update((current) => ({ ...current, [claimId]: officerId }));
  }

  async assign(claim: ClaimSummary): Promise<void> {
    const officerId = this.selectedOfficer(claim.id);
    if (!officerId || this.busyId()) return;
    this.busyId.set(claim.id);
    this.error.set(null);
    this.success.set(null);
    try {
      await firstValueFrom(this.api.assignClaim(claim.id, officerId));
      const officer = this.officers().find((item) => item.id === officerId);
      this.success.set(`${claim.claimNumber} ${claim.assignedOfficerId ? 'reassigned' : 'assigned'} to ${officer?.fullName ?? 'the selected officer'}.`);
      this.selected.update((current) => {
        const next = { ...current };
        delete next[claim.id];
        return next;
      });
      await this.reload(false);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busyId.set(null);
    }
  }

  private async reload(showSpinner = true): Promise<void> {
    if (showSpinner) this.loading.set(true);
    this.error.set(null);
    try {
      const [officers, workload, unassigned, all] = await Promise.all([
        firstValueFrom(this.api.getManagerOfficers()),
        firstValueFrom(this.api.getManagerWorkload()),
        firstValueFrom(this.api.getManagerClaims({ unassigned: true, page: 1, pageSize: 50 })),
        firstValueFrom(this.api.getManagerClaims({ page: 1, pageSize: 100 })),
      ]);
      const activeById = new Map(workload.officers.map((item) => [item.officerId, item.activeClaims]));
      this.officers.set(officers.map((officer) => ({ ...officer, activeClaims: activeById.get(officer.id) ?? 0 })));
      this.unassigned.set(unassigned.items);
      this.allClaims.set(all.items);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
