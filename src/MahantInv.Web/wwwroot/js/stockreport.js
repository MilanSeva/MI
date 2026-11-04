// Reports page (Views/StockReport/Index.cshtml); data from api/reports/*
let reportGridAPI;
const qty = p => p.value == null ? '' : Math.round(p.value * 100) / 100;

class StockReport {
    static current = 'usage';

    static #isoDate(d) {
        return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
    }

    static Show(report) {
        StockReport.current = report;
        $('[data-report]').removeClass('active');
        $(`[data-report="${report}"]`).addClass('active');
        $('[data-filters]').addClass('d-none');
        $(`[data-filters="${report}"]`).removeClass('d-none');
        StockReport.Load();
    }

    static async Load() {
        let url, columns;
        switch (StockReport.current) {
            case 'usage':
                url = `api/reports/usage?from=${$('#UsageFrom').val()}&to=${$('#UsageTo').val()}&groupBy=${$('#UsageGroupBy').val()}`;
                break;
            case 'reorder':
                url = `api/reports/reorder?days=${$('#ReorderDays').val() || 30}&coverDays=${$('#ReorderCover').val() || 30}`;
                columns = [
                    { headerName: 'Product', field: 'name', minWidth: 220, pinned: 'left' },
                    { headerName: 'ગુજરાતી નામ', field: 'gujaratiName', minWidth: 160 },
                    { headerName: 'Stock', field: 'stock', valueFormatter: qty },
                    { headerName: 'Reorder Level', field: 'reorderLevel', valueFormatter: qty },
                    { headerName: 'Sold', field: 'sold', valueFormatter: qty },
                    { headerName: 'Avg / Day', field: 'avgPerDay' },
                    {
                        headerName: 'Days Left', field: 'daysLeft', valueFormatter: p => p.value == null ? 'no sales' : p.value,
                        cellStyle: p => p.value != null && p.value <= 7 ? { color: '#ff6b6b', fontWeight: 'bold' } : null
                    },
                    { headerName: 'Bulk Name', field: 'orderBulkName' },
                    { headerName: 'Bulk Qty', field: 'orderBulkQuantity' },
                    { headerName: 'Suggested Order', field: 'suggested', cellStyle: { fontWeight: 'bold' } },
                ];
                break;
            case 'slow':
                url = `api/reports/slow-moving?days=${$('#SlowDays').val() || 90}`;
                columns = [
                    { headerName: 'Product', field: 'name', minWidth: 220 },
                    { headerName: 'ગુજરાતી નામ', field: 'gujaratiName', minWidth: 160 },
                    { headerName: 'Stock', field: 'stock', valueFormatter: qty },
                    { headerName: 'Last Sale', field: 'lastSale', valueFormatter: p => p.value ? moment(p.value).format('DD-MMM-YYYY') : 'never' },
                    { headerName: 'Days Since Sale', field: 'daysSinceLastSale', valueFormatter: p => p.value == null ? 'never sold' : p.value },
                ];
                break;
        }

        reportGridAPI.setGridOption('loading', true);
        try {
            const response = await fetch(baseUrl + url);
            if (!response.ok) throw new Error(response.status);
            let rows = await response.json();
            if (StockReport.current === 'usage') {
                // One column per period; values come from row.periods
                columns = [
                    { headerName: 'Product', field: 'productName', minWidth: 220, pinned: 'left' },
                    { headerName: 'ગુજરાતી નામ', field: 'gujaratiName', minWidth: 160 },
                    ...rows.periods.map(period => ({
                        headerName: period, colId: period, minWidth: 90,
                        valueGetter: p => p.data.periods[period] ?? 0, valueFormatter: qty
                    })),
                    { headerName: 'Total', field: 'total', valueFormatter: qty, cellStyle: { fontWeight: 'bold' }, pinned: 'right' },
                ];
                rows = rows.rows;
            }
            reportGridAPI.setGridOption('columnDefs', columns);
            reportGridAPI.setGridOption('rowData', rows);
        }
        catch (error) {
            console.log(error);
            reportGridAPI.setGridOption('rowData', []);
            toastr.error('Could not load the report', '', { positionClass: 'toast-top-center' });
        }
        finally {
            reportGridAPI.setGridOption('loading', false);
        }
    }

    static Export() {
        reportGridAPI.exportDataAsCsv({ fileName: `${StockReport.current}-report-${StockReport.#isoDate(new Date())}.csv` });
    }

    static init() {
        const today = new Date();
        $('#UsageTo').val(StockReport.#isoDate(today));
        $('#UsageFrom').val(StockReport.#isoDate(new Date(today.getFullYear(), today.getMonth() - 2, 1)));

        reportGridAPI = agGrid.createGrid(document.querySelector('#reportGrid'), {
            columnDefs: [],
            defaultColDef: { sortable: true, resizable: true, filter: true, flex: 1, minWidth: 90 },
            pagination: true,
            paginationAutoPageSize: true,
            overlayNoRowsTemplate: '<span>Nothing to show for these settings.</span>',
            theme: agGrid.themeQuartz.withParams({
                backgroundColor: "#1e2838",
                foregroundColor: "#FFFFFFCC",
                browserColorScheme: "dark",
            }, "dark-red"),
        });
        document.body.dataset.agThemeMode = "dark-red";
        StockReport.Load();
    }
}

// ag-grid is loaded after page scripts, so wait for window load
$(window).on('load', StockReport.init);
