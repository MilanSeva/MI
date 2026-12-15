// Please see documentation at https://docs.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// Category multi-select: typeahead from api/categories/search, and any typed name can be added as a new tag.
// Option values are category names; api/product/save maps them to existing categories or creates new ones.
function initCategorySelect2($select, $dropdownParent) {
    $select.select2({
        dropdownParent: $dropdownParent,
        placeholder: 'Search or add Category',
        closeOnSelect: true,
        tags: true,
        ajax: {
            url: baseUrl + 'api/categories/search',
            dataType: 'json',
            delay: 250,
            data: params => ({ query: params.term || '' }),
            processResults: data => ({ results: data.map(c => ({ id: c.name, text: c.name })) })
        },
        createTag: params => {
            let term = $.trim(params.term);
            return term === '' ? null : { id: term, text: term, newTag: true };
        },
        // Don't offer "Foo (new)" when the search already returned "foo"
        insertTag: (data, tag) => {
            let exists = data.some(d => (d.text || '').toLowerCase() === tag.text.toLowerCase());
            if (!exists) data.unshift(tag);
        },
        templateResult: data => data.newTag ? $('<span>').text(data.text + ' (new)') : data.text
    });
}

// Fills the Product Name / Gujarati Name <datalist>s of an Add/Edit Product modal from a list of products
// ({ name, gujaratiName }), so typing shows existing names as suggestions. Browser-native, so no extra library.
function fillProductNameSuggestions($modal, products) {
    const fill = (selector, values) => {
        const unique = [...new Set(values.map(v => (v || '').trim()).filter(v => v !== ''))]
            .sort((a, b) => a.localeCompare(b));
        $modal.find(selector).empty().append(unique.map(v => $('<option>').attr('value', v)));
    };
    fill('#ProductNameSuggestions', products.map(p => p.name));
    fill('#ProductGujaratiNameSuggestions', products.map(p => p.gujaratiName));
}

// Selling more than the recorded stock is allowed; remind the user to enter the purchase so stock catches up
function warnIfNegativeStock(currentStock, productName) {
    if (typeof currentStock === 'number' && currentStock < 0) {
        const name = productName ? productName + ': ' : '';
        toastr.warning(`${name}stock is now ${Math.round(currentStock * 100) / 100}. Add the purchase entry to bring it up to date.`, 'Negative stock', { positionClass: 'toast-top-center', timeOut: 8000 });
    }
}

// Excel export for AG Grid Community (exportDataAsExcel is Enterprise-only).
// Builds an .xlsx with SheetJS (open source, loaded in _Layout) from the grid's displayed columns and
// filtered + sorted rows. Values go through each column's valueGetter/valueFormatter, so the sheet
// matches what the user sees; plain numbers stay numeric. Columns with no header (action buttons) are skipped.
function exportGridToExcel(gridApi, fileName, options) {
    options = options || {};
    if (!gridApi) return;
    if (typeof XLSX === 'undefined') {
        toastr.error('Excel export library failed to load.', '', { positionClass: 'toast-top-center' });
        return;
    }
    const exclude = options.excludeColIds || [];
    const columns = gridApi.getAllDisplayedColumns().filter(col => {
        const def = col.getColDef();
        return (def.headerName || '').trim() !== '' && !exclude.includes(col.getColId());
    });
    const rows = [columns.map(col => col.getColDef().headerName)];
    gridApi.forEachNodeAfterFilterAndSort(node => {
        if (node.group || !node.data) return;
        rows.push(columns.map(col => {
            const raw = gridApi.getCellValue({ rowNode: node, colKey: col });
            if (typeof raw === 'number' && !col.getColDef().valueFormatter) return raw;
            const shown = gridApi.getCellValue({ rowNode: node, colKey: col, useFormatted: true });
            return shown == null ? '' : (Array.isArray(shown) ? shown.join(', ') : shown);
        }));
    });
    const sheet = XLSX.utils.aoa_to_sheet(rows);
    sheet['!cols'] = columns.map((col, i) => ({
        wch: Math.min(60, Math.max(8, ...rows.map(r => String(r[i] ?? '').length)) + 2)
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, sheet, (options.sheetName || 'Sheet1').substring(0, 31));
    XLSX.writeFile(book, fileName);
}

// Sell / Quick Sell: show the picked product's current stock under the product box.
// Read fresh from the server on every pick, because the product list is loaded once and stock changes with each sale.
let _productStockRequest = 0;
async function showProductStock(productId, target) {
    const $target = $(target);
    const request = ++_productStockRequest;
    $target.empty();
    if (!productId) return;
    $target.append($('<span class="text-white-50">').text('Checking stock…'));
    try {
        const response = await fetch(baseUrl + 'api/product/' + encodeURIComponent(productId) + '/stock', { headers: { 'Accept': 'application/json' } });
        if (request !== _productStockRequest) return; // another product was picked meanwhile
        if (!response.ok) throw new Error('HTTP ' + response.status);
        const stock = await response.json();
        const quantity = Math.round(stock.currentStock * 100) / 100;
        let css = 'bg-success', note = '';
        if (quantity <= 0) { css = 'bg-danger'; note = quantity < 0 ? ' (negative: purchase entry missing)' : ' (out of stock)'; }
        else if (stock.reorderLevel != null && quantity < stock.reorderLevel) { css = 'bg-warning text-dark'; note = ' (below reorder level ' + stock.reorderLevel + ')'; }
        $target.empty()
            .append($('<span class="text-white-50 me-1">').text('Current stock:'))
            .append($('<span class="badge ' + css + '">').text(quantity + (stock.unitTypeCode ? ' ' + stock.unitTypeCode : '')))
            .append($('<span class="text-white-50 ms-1">').text(note));
    } catch (e) {
        if (request !== _productStockRequest) return;
        console.log('err:', e);
        $target.empty().append($('<span class="text-warning">').text('Could not load the current stock'));
    }
}
