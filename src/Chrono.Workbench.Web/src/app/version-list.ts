import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { firstValueFrom } from 'rxjs';
import { API, Version, WindowColumn, diagnostic } from './api';
import { Icon } from './icon';

interface VersionPage {
  items: Version[];
  nextCursor: string | null;
}

@Component({
  selector: 'wb-version-list',
  imports: [Icon, MatButtonModule],
  template: `
    @if (error()) {
      <p role="alert">{{ error() }} <button type="button" matButton (click)="load(0)">Restart</button></p>
    }
    @if (busy()) { <p role="status">Loading versions…</p> }
    @if (page(); as result) {
      @for (version of result.items; track version.versionId) {
        <div class="history-row" [class.selected]="version.versionId === selected()">
          <div>
            <strong>v{{ version.revisionNumber }} · {{ version.operation }}</strong>
            · {{ version.pointCount }} points
            @if (version.versionId === selected()) { · {{ action() === 'Pin' ? 'Displayed' : 'Selected' }} }
            <small>{{ version.minAt }} – {{ version.maxAt }}</small>
            <small>{{ version.versionId }}</small>
          </div>
          <button type="button" matButton="outlined" [disabled]="busy()" (click)="choose.emit(version)">
            {{ action() }} v{{ version.revisionNumber }}
          </button>
        </div>
      } @empty {
        <p>No published versions yet.</p>
      }
      @if (index() || result.nextCursor) {
        <nav aria-label="Version pages">
          <button type="button" class="icon" aria-label="Previous versions" [disabled]="busy() || !index()"
                  (click)="load(index() - 1)"><wb-icon name="back"/></button>
          <span aria-live="polite">Page {{ index() + 1 }}</span>
          <button type="button" class="icon" aria-label="Next versions" [disabled]="busy() || !result.nextCursor"
                  (click)="load(index() + 1)"><wb-icon name="next"/></button>
        </nav>
      }
    }
  `
})
export class VersionList implements OnInit {
  readonly seriesId = input.required<string>();
  readonly selected = input<string | null>();
  readonly action = input.required<'Pin' | 'Restore' | 'View'>();
  readonly choose = output<Version>();
  readonly page = signal<VersionPage | null>(null);
  readonly index = signal(0);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly http = inject(HttpClient);
  private readonly cursors: string[] = [];

  ngOnInit() {
    this.load(0);
  }

  async load(index: number) {
    this.error.set('');
    this.busy.set(true);
    try {
      const params: Record<string, string> = { limit: '5' };
      if (index) params['cursor'] = this.cursors[index - 1];
      const page = await firstValueFrom(this.http.get<VersionPage>(
        API + '/series/' + this.seriesId() + '/versions', { params }));
      this.cursors.length = index;
      if (page.nextCursor) this.cursors.push(page.nextCursor);
      this.page.set(page);
      this.index.set(index);
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }
}

@Component({
  selector: 'wb-version-dialog',
  imports: [MatButtonModule, MatDialogModule, VersionList],
  template: `
    <h2 mat-dialog-title>Choose version</h2>
    <mat-dialog-content>
      <strong>{{ column.displayName }}</strong>
      <p class="hint">A pin keeps this column on one version. Following columns advance together on refresh.</p>
      <wb-version-list action="Pin" [seriesId]="column.seriesId" [selected]="column.resolvedVersionId"
                       (choose)="dialog.close($event.versionId)"/>
    </mat-dialog-content>
    <mat-dialog-actions>
      <button matButton mat-dialog-close>Cancel</button>
      <button matButton="filled" (click)="dialog.close(null)">Follow Current</button>
    </mat-dialog-actions>
  `
})
export class VersionDialog {
  readonly column = inject<WindowColumn>(MAT_DIALOG_DATA);
  readonly dialog = inject(MatDialogRef<VersionDialog, string | null>);
}
