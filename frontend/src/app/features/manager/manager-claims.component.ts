import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  CLAIM_STATUSES,
  claimTypeLabel,
  MARKETS,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import { ClaimSummary, Officer, PagedResult } from '../../core/models';

@Component({
  selector: 'app-manager-claims',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatPaginatorModule,
  ],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal</div>
          <h1>All claims</h1>
          <p>Every motor and property claim across permitted APAC markets.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/assignment"><mat-icon>assignment_ind</mat-icon>Assignment board</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <form [formGroup]="filterForm" (ngSubmit)="applyFilters()" class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field grow">
          <mat-label>Search</mat-label>
          <mat-icon matPrefix>search</mat-icon>
          <input matInput formControlName="search" placeholder="Claim, customer, policy, description…" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Status</mat-label>
          <mat-select formControlName="status">
            <mat-option value="">All statuses</mat-option>
            @for (item of statuses; track item) { <mat-option [value]="item">{{ statusLabel(item) }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Market</mat-label>
          <mat-select formControlName="market">
            <mat-option value="">All markets</mat-option>
            @for (market of markets; track market.code) { <mat-option [value]="market.code">{{ market.code }} · {{ market.name }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Claim type</mat-label>
          <mat-select formControlName="claimType">
            <mat-option value="">All types</mat-option>
            <mat-option value="MOTOR">Motor</mat-option>
            <mat-option value="PROPERTY">Property</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Priority</mat-label>
          <mat-select formControlName="priority">
            <mat-option value="">All priorities</mat-option>
            @for (item of priorities; track item) { <mat-option [value]="item">{{ titleCase(item) }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Assigned officer</mat-label>
          <mat-select formControlName="officer">
            <mat-option value="">All officers</mat-option>
            <mat-option value="unassigned">Unassigned</mat-option>
            @for (officer of officers(); track officer.id) { <mat-option [value]="officer.id">{{ officer.fullName }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Overdue</mat-label>
          <mat-select formControlName="overdue">
            <mat-option value="">Any</mat-option>
            <mat-option value="true">Overdue only</mat-option>
          </mat-select>
        </mat-form-field>
        <div class="filter-actions">
          <button mat-flat-button color="primary" type="submit"><mat-icon>filter_alt</mat-icon>Apply</button>
          <button mat-stroked-button type="button" (click)="resetFilters()">Reset</button>
        </div>
      </form>

      <section class="card">
        <div class="card-header">
          <div><h2>Claim register</h2><p>{{ result()?.totalCount ?? 0 }} claim{{ (result()?.totalCount ?? 0) === 1 ? '' : 's' }} match this view</p></div>
        </div>
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading claims…</span></div>
        } @else if (!result() || result()!.items.length === 0) {
          <div class="empty-state">
            <div class="empty-icon"><mat-icon>search_off</mat-icon></div>
            <h3>No claims match</h3>
            <p>Adjust the filters to see claims across your markets.</p>
          </div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claim</th>
                  <th>Customer</th>
                  <th>Market / type</th>
                  <th class="text-right">Claimed</th>
                  <th class="text-right">Reserve</th>
                  <th class="text-right">Exposure</th>
                  <th>Priority</th>
                  <th>Officer</th>
                  <th>Status</th>
                  <th>Updated</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (claim of result()!.items; track claim.id) {
                  <tr>
                    <td><a class="table-link" [routerLink]="['/manager/claims', claim.id]">{{ claim.claimNumber }}</a><div class="cell-sub">{{ claim.policyNumber }}</div></td>
                    <td>{{ claim.customerName }}</td>
                    <td><span class="market-badge">{{ claim.market }}</span> {{ claimTypeLabel(claim.claimType) }}</td>
                    <td class="text-right"><strong>{{ myr(claim.claimedAmountMyr) }}</strong>@if (claim.currency !== 'MYR') { <div class="cell-sub">{{ money(claim.claimedAmount, claim.currency) }}</div> }</td>
                    <td class="text-right">{{ myr(claim.estimatedReserveMyr) }}</td>
                    <td class="text-right"><strong>{{ myr(claim.outstandingExposureMyr) }}</strong></td>
                    <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                    <td>{{ claim.assignedOfficerName || 'Unassigned' }}</td>
                    <td>
                      <span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span>
                      @if (claim.isOverdue) { <div class="cell-sub overdue-text"><mat-icon>schedule</mat-icon>Overdue</div> }
                    </td>
                    <td>{{ timeAgo(claim.updatedAt) }}</td>
                    <td class="text-right"><a mat-stroked-button [routerLink]="['/manager/claims', claim.id]">Open</a></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <mat-paginator
            [length]="result()!.totalCount"
            [pageSize]="pageSize"
            [pageIndex]="page() - 1"
            [pageSizeOptions]="[5, 10, 20, 50]"
            (page)="onPage($event)"
            showFirstLastButtons
          />
        }
      </section>
    </div>
  `,
})
export class ManagerClaimsComponent {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly page = signal(1);
  pageSize = 10;
  readonly result = signal<PagedResult<ClaimSummary> | null>(null);
  readonly officers = signal<Officer[]>([]);
  readonly statuses = CLAIM_STATUSES;
  readonly priorities = ['CRITICAL', 'HIGH', 'MEDIUM', 'LOW'];
  readonly markets = MARKETS;

  readonly filterForm = this.fb.nonNullable.group({
    search: [''],
    status: [''],
    market: [''],
    claimType: [''],
    priority: [''],
    officer: [''],
    overdue: [''],
  });

  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly priorityTone = priorityTone;
  readonly claimTypeLabel = claimTypeLabel;
  readonly titleCase = titleCase;
  readonly timeAgo = timeAgo;
  readonly money = money;
  readonly myr = myr;

  async ngOnInit(): Promise<void> {
    try {
      this.officers.set(await firstValueFrom(this.api.getManagerOfficers()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
    await this.load();
  }

  applyFilters(): void {
    this.page.set(1);
    void this.load();
  }

  resetFilters(): void {
    this.filterForm.reset({ search: '', status: '', market: '', claimType: '', priority: '', officer: '', overdue: '' });
    this.page.set(1);
    void this.load();
  }

  onPage(event: PageEvent): void {
    this.pageSize = event.pageSize;
    this.page.set(event.pageIndex + 1);
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const raw = this.filterForm.getRawValue();
      const officer = raw.officer;
      this.result.set(
        await firstValueFrom(
          this.api.getManagerClaims({
            search: raw.search,
            status: raw.status,
            market: raw.market,
            claimType: raw.claimType,
            priority: raw.priority,
            assignedOfficerId: officer && officer !== 'unassigned' ? officer : undefined,
            unassigned: officer === 'unassigned' ? true : undefined,
            overdue: raw.overdue === 'true' ? true : undefined,
            page: this.page(),
            pageSize: this.pageSize,
          })
        )
      );
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
