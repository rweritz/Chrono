import { Component, inject, viewChild, ElementRef, ViewContainerRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltip } from '@angular/material/tooltip';
import { FormulaDialog, FormulaResult } from './formula-dialog';
import { OriginDialog } from './origin-dialog';
import { Icon } from './icon';
import { ImportDialog } from './import-dialog';
import { Library } from './library';
import { SheetStore } from './sheet-store';

@Component({
  selector: 'chrono-app',
  imports: [FormsModule, Icon, Library, MatButtonModule, MatDialogModule, MatMenuModule, MatTooltip],
  providers: [SheetStore],
  templateUrl: './workbench.html'
})
export class Workbench {
  readonly originDialog = OriginDialog;
  private readonly viewContainerRef = inject(ViewContainerRef);
  readonly dialog = inject(MatDialog);
  private readonly toast = inject(MatSnackBar);
  private readonly library = viewChild.required(Library);
  private readonly viewport = viewChild<ElementRef<HTMLElement>>('viewport');
  readonly sheet = inject(SheetStore);
  from = '';
  to = '';

  constructor() {
    this.sheet.refresh();
  }

  formula(seriesId?: string, displayName?: string) {
    this.dialog.open(FormulaDialog, {
      viewContainerRef: this.viewContainerRef, width: '960px', maxWidth: '96vw',
      data: seriesId ? { seriesId, displayName } : null
    }).afterClosed().subscribe((result?: FormulaResult) => {
      if (!result) return;
      const { saved, newName } = result;
      this.sheet.formulaSaved(saved, newName);
      if (newName) this.library().search(newName);
      this.toast.open(saved.outcome === 'NoChange' ? 'No change to the saved formula' : 'Formula saved',
        'Dismiss', { duration: 3000 });
    });
  }

  importCsv() {
    this.dialog.open(ImportDialog, { width: '540px', maxWidth: '96vw' })
      .afterClosed().subscribe((name?: string) => {
        if (!name) return;
        this.library().search(name);
        this.toast.open(name + ' added to your library', 'Dismiss', { duration: 4000 });
      });
  }

  async turn(offset: number) {
    await this.sheet.navigate(this.sheet.pageIndex() + offset);
    this.viewport()?.nativeElement.scrollTo({ top: 0 });
  }

  dates() {
    this.sheet.navigate(0, {
      ...(this.from && { from: this.from + 'T00:00:00Z' }),
      ...(this.to && { to: this.to + 'T00:00:00Z' })
    });
  }
}
