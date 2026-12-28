import { Component, input } from '@angular/core';

const paths = {
  moon: 'M21 13A9 9 0 0 1 11 3a9 9 0 1 0 10 10Z',
  sun: 'M17 12a5 5 0 1 1-10 0 5 5 0 0 1 10 0ZM12 2v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1',
  upload: 'M12 16V3m-6 6 6-6 6 6M4 15v4q0 2 2 2h12q2 0 2-2v-4',
  search: 'M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0Zm-2 5 6 6',
  chart: 'M3 16l5-6 5 3 8-8M3 20h18',
  file: 'M6 2h8l5 5v15H5V2h1m8 0v6h5M9 12h6m-6 5h6',
  formula: 'M15 4q-5-3-6 4l-1 8q-1 7-6 4m3-10h8m1 4 7 7m0-7-7 7',
  edit: 'M4 16L16 4q2-2 4 0t0 4L8 20l-5 1ZM14 6l4 4',
  add: 'M5 12h14M12 5v14',
  close: 'M5 5l14 14m0-14L5 19',
  back: 'M15 5l-7 7 7 7',
  next: 'M9 5l7 7-7 7',
  refresh: 'M20 5v5h-5m5 0a8.3 8.3 0 1 0-.8 6',
  check: 'M4 13l5 5L20 6',
  calendar: 'M4 5h16v16H4Zm0 5h16M8 3v4m8-4v4',
  sheet: 'M3 4h18v16H3ZM3 10h18M10 10v10M3 15h18',
  clock: 'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0ZM12 7v5l3 2',
  menu: 'M12 5v.1M12 12v.1M12 19v.1',
  stack: 'M3 7l9-4 9 4-9 4Zm0 5 9 4 9-4M3 17l9 4 9-4'
};

@Component({
  selector: 'wb-icon',
  host: { 'aria-hidden': 'true' },
  template: `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor"
         [attr.stroke-width]="name() === 'menu' ? 3.5 : 1.8"
         stroke-linecap="round" stroke-linejoin="round">
      <path [attr.d]="paths[name()]"/>
    </svg>
  `
})
export class Icon {
  readonly name = input.required<keyof typeof paths>();
  readonly paths = paths;
}
