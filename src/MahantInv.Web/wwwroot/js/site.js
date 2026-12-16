// Select2 otherwise copies the width of the <select>, which is 0 inside a closed dialog
$.fn.select2.defaults.set('width', '100%');

// AG Grid theme built from Bootstrap's CSS variables, so every grid follows the light/dark mode and the skin live.
function gridTheme() {
    return agGrid.themeQuartz.withParams({
        backgroundColor: 'var(--bs-body-bg)',
        foregroundColor: 'var(--bs-body-color)',
        borderColor: 'var(--bs-border-color)',
        accentColor: 'var(--bs-primary)',
        headerBackgroundColor: 'var(--bs-tertiary-bg)',
        fontFamily: 'inherit',
        browserColorScheme: 'inherit',
    });
}

// Creates a grid with the shared theme. On phones and tablets columns keep a readable width and the grid scrolls
// sideways, instead of squeezing every column into the screen.
function createAppGrid(element, options) {
    options.theme = gridTheme();
    if (window.innerWidth < 992 && options.defaultColDef) {
        options.defaultColDef.minWidth = Math.max(options.defaultColDef.minWidth || 0, 130);
    }
    return agGrid.createGrid(element, options);
}

const escapeHtml = value => $('<i>').text(value ?? '').html();

// Fills {name} and {a.b} placeholders from an object, HTML-escaped; missing values become ''
function fillTemplate(template, values) {
    return template.replace(/{([^{}]*)}/g, (_, path) =>
        escapeHtml(path.split('.').reduce((value, key) => value?.[key], values)));
}

// Select2 templates for the product pickers (Sell, Quick Sell, Purchase)
function productResult(product) {
    if (product.loading) return product.text;
    return $(`<div class="product-result">
        <img src="${escapeHtml(product.picturePath)}" alt="">
        <div>
            <div class="fw-bold">${escapeHtml(product.gujaratiName)}</div>
            <div class="small">${escapeHtml(product.description)}</div>
            <div class="product-result-meta">
                <span>${escapeHtml(product.size)}${escapeHtml(product.unitTypeCode)}</span>
                <span>${escapeHtml(product.company)}</span>
                <span>${escapeHtml(product.storage)}</span>
            </div>
        </div>
    </div>`);
}
// The placeholder is passed in as { text } without a name
const productSelection = product => product.name || product.text;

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
    $target.append($('<span class="text-body-secondary">').text('Checking stock…'));
    try {
        const response = await fetch(baseUrl + 'api/product/' + encodeURIComponent(productId) + '/stock', { headers: { 'Accept': 'application/json' } });
        if (request !== _productStockRequest) return; // another product was picked meanwhile
        if (!response.ok) throw new Error('HTTP ' + response.status);
        const stock = await response.json();
        const quantity = Math.round(stock.currentStock * 100) / 100;
        let css = 'bg-success', note = '';
        if (quantity <= 0) { css = 'bg-danger'; note = quantity < 0 ? ' (negative: purchase entry missing)' : ' (out of stock)'; }
        else if (stock.reorderLevel != null && quantity < stock.reorderLevel) { css = 'text-bg-warning'; note = ' (below reorder level ' + stock.reorderLevel + ')'; }
        $target.empty()
            .append($('<span class="text-body-secondary me-1">').text('Current stock:'))
            .append($('<span class="badge ' + css + '">').text(quantity + (stock.unitTypeCode ? ' ' + stock.unitTypeCode : '')))
            .append($('<span class="text-body-secondary ms-1">').text(note));
    } catch (e) {
        if (request !== _productStockRequest) return;
        console.log('err:', e);
        $target.empty().append($('<span class="text-warning-emphasis">').text('Could not load the current stock'));
    }
}
