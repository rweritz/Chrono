import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { firstValueFrom } from 'rxjs';
import { API, Series, diagnostic } from './api';
import { OriginDialog } from './origin-dialog';
import { SheetStore } from './sheet-store';
import { VersionList } from './version-list';

type Action = 'Rename' | 'Archive' | 'Insert' | 'History';

@Component({
  selector: 'wb-series-dialog',
  imports: [FormsModule, MatButtonModule, MatDialogModule, VersionList],
  template: `
    <h2 mat-dialog-title>{{ action === 'History' ? 'Version history' : action + ' series' }}</h2>
    <mat-dialog-content>
      <strong>{{ series.displayName }}</strong>
      <p class="hint">Formula name <code>{{ series.formulaName }}</code> is permanent.</p>
      @switch (action) {
        @case ('Rename') {
          <label>Display name<input [(ngModel)]="name" maxlength="200" (keydown.enter)="submit()"></label>
        }
        @case ('Archive') {
          <p>Hide this series from the default library. Its history and sheet columns remain available.</p>
        }
        @case ('Insert') {
          <label>Position
            <select [(ngModel)]="before">
              @for (column of sheet.page()?.columns; track column.id) {
                <option [value]="column.id">Before {{ $index + 1 }} · {{ column.displayName }}</option>
              }
              <option value="">Last column</option>
            </select>
          </label>
        }
        @case ('History') {
          <wb-version-list action="View" [seriesId]="series.id" (choose)="origin($event.versionId)"/>
        }
      }
      @if (error()) { <p role="alert">{{ error() }}</p> }
    </mat-dialog-content>
    <mat-dialog-actions>
      <button matButton mat-dialog-close [disabled]="busy()">{{ action === 'History' ? 'Close' : 'Cancel' }}</button>
      @if (action !== 'History') {
        <button matButton="filled" [disabled]="busy() || !name.trim()" (click)="submit()">{{ action }}</button>
      }
    </mat-dialog-actions>
  `
})
export class SeriesDialog {
  private readonly data = inject<{ series: Series; action: Action }>(MAT_DIALOG_DATA);
  readonly series = this.data.series;
  readonly action = this.data.action;
  readonly sheet = inject(SheetStore);
  private readonly dialog = inject(MatDialog);
  private readonly ref = inject(MatDialogRef<SeriesDialog, Series>);
  private readonly http = inject(HttpClient);
  readonly error = signal('');
  readonly busy = signal(false);
  name = this.series.displayName;
  before = '';

  origin(versionId: string) {
    this.dialog.open(OriginDialog, {
      data: { seriesId: this.series.id, resolvedVersionId: versionId }, width: '580px', maxWidth: '96vw'
    });
  }

  async submit() {
    if (this.busy() || !this.name.trim()) return;
    if (this.action === 'Insert') {
      this.sheet.add(this.series.id, this.before || undefined);
      this.ref.close();
      return;
    }
    const url = API + '/series/' + this.series.id;
    this.busy.set(true);
    this.ref.disableClose = true;
    try {
      const updated = await firstValueFrom(this.action === 'Archive'
        ? this.http.post<Series>(url + '/archive', {})
        : this.http.put<Series>(url + '/display-name', { displayName: this.name.trim() }));
      this.sheet.metadata(updated);
      this.ref.close(updated);
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
      this.ref.disableClose = false;
    }
  }
}
