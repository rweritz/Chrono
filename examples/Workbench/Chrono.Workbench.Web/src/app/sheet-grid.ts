import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, TemplateRef, computed, inject, input } from '@angular/core';
import { AgGridAngular, IHeaderAngularComp } from 'ag-grid-angular';
import {
  CellStyleModule, ColDef, ColumnApiModule, ColumnMovedEvent, DragAndDropModule,
  IDatasource, IHeaderParams, InfiniteRowModelModule, themeQuartz
} from 'ag-grid-community';
import { SheetWindow, WindowColumn } from './api';
import { SheetStore, blockSize } from './sheet-store';

type Row = SheetWindow['rows'][number];
type Header = TemplateRef<{ $implicit: WindowColumn; index: number }>;

@Component({
  selector: 'wb-grid-header',
  imports: [NgTemplateOutlet],
  template: '<ng-container [ngTemplateOutlet]="template" [ngTemplateOutletContext]="context"/>'
})
class GridHeader implements IHeaderAngularComp {
  template!: Header;
  context!: { $implicit: WindowColumn; index: number };

  agInit(params: IHeaderParams & { headerTemplate: Header; metadata: WindowColumn; index: number }) {
    this.template = params.headerTemplate;
    this.context = { $implicit: params.metadata, index: params.index };
    params.eGridHeader.dataset['version'] = params.metadata.resolvedVersionId ?? '';
  }

  refresh() { return false; }
}

@Component({
  selector: 'wb-sheet-grid',
  imports: [AgGridAngular],
  template: `
    <ag-grid-angular [modules]="modules" [theme]="theme" [columnDefs]="definitions()"
      [defaultColDef]="defaults" [rowHeight]="38" [headerHeight]="100"
      [suppressDragLeaveHidesColumns]="true" [suppressMovableColumns]="sheet.editingBlocked()"
      (columnMoved)="moved($event)" rowModelType="infinite" [datasource]="source"
      [cacheBlockSize]="size" [maxBlocksInCache]="3" [maxConcurrentDatasourceRequests]="1"
      [infiniteInitialRowCount]="size" [cacheOverflowSize]="size"/>
  `
})
export class SheetGrid {
  readonly sheet = inject(SheetStore);
  private readonly ref = inject(DestroyRef);
  readonly header = input.required<Header>();
  readonly columns = input.required<WindowColumn[]>();
  readonly modules = [InfiniteRowModelModule, ColumnApiModule, DragAndDropModule, CellStyleModule];
  readonly theme = themeQuartz.withParams({
    browserColorScheme: 'inherit',
    fontFamily: 'Inter, sans-serif', fontSize: 13, foregroundColor: 'var(--ink)', backgroundColor: 'var(--surface)',
    headerBackgroundColor: 'var(--alt)', accentColor: 'var(--accent)', borderColor: 'var(--line)',
    rowHoverColor: 'var(--alt)', wrapperBorder: false, wrapperBorderRadius: 0
  });
  readonly size = blockSize;
  readonly defaults: ColDef<Row> = { sortable: false, lockPinned: true, minWidth: 240, cellDataType: false };
  readonly definitions = computed<ColDef<Row>[]>(() => [
    {
      colId: 'timestamp', headerName: 'Timestamp · UTC', pinned: 'left', lockPosition: 'left',
      suppressMovable: true, cellClass: 'utc', width: 250,
      valueGetter: p => p.data?.at.replace('T', ' ').replace('Z', '')
    },
    ...this.columns().map((column, index): ColDef<Row> => ({
      colId: column.id, headerName: column.displayName, width: 282,
      headerComponent: GridHeader,
      headerComponentParams: { headerTemplate: this.header(), metadata: column, index },
      valueGetter: p => p.data && (p.data.values[column.id] ?? '—'),
      cellClass: p => p.value === '—' ? 'number gap' : 'number'
    }))
  ]);

  readonly source: IDatasource<Row> = {
    getRows: async params => {
      const result = await this.sheet.block(params.startRow / blockSize, () => !this.ref.destroyed);
      if (this.ref.destroyed) return;
      if (!result) return params.failCallback();
      params.successCallback(result.rows, result.nextCursor ? undefined : params.startRow + result.rows.length);
    }
  };

  async moved(event: ColumnMovedEvent<Row>) {
    if (!event.finished || !event.column || event.toIndex == null || event.source === 'api') return;
    const id = event.column.getColId();
    const target = event.toIndex - 1; // timestamp is locked at position 0
    if (target < 0 || this.columns()[target]?.id === id) return;
    if (!this.sheet.editingBlocked()) await this.sheet.move(id, target);
    if (!this.ref.destroyed) {
      // On failed PUTs discard the grid's local drag order.
      event.api.applyColumnState({ state: this.definitions().map(c => ({ colId: c.colId! })), applyOrder: true });
    }
  }
}
