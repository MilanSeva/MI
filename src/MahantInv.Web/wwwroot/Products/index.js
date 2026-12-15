let productGridAPI;
let defaultFilters;
function ActionCellRenderer() { }

ActionCellRenderer.prototype.init = function (params) {
    this.params = params;
    this.eGui = document.createElement('span');
    var btn = '';
    if (params.data.enabled) {
        if (Perm.has('Product.Edit')) {
            btn += '<a href="#" class="link-primary" onclick="Common.OpenModal(this)" data-id="' + params.data.id + '" data-target="AddEditProduct" title="Edit"><i class="bi bi-pencil-square fs-6"></i></a>';
            btn += ' <a href="#" class="link-warning" onclick="Stock.OpenAdjust(this); return false;" data-id="' + params.data.id + '" title="Adjust stock"><i class="bi bi-box-seam fs-6"></i></a>';
        }
        if (Perm.has('Product.Delete')) {
            btn += ' <a href="#" class="link-danger" onclick="Common.DeleteProduct(this)" data-id="' + params.data.id + '" title="Delete"><i class="bi bi-trash3 fs-6"></i></a>';
        }
    }
    else {
        btn += '<span class="badge badge-dark">Deleted</span>';
    }
    btn += ' <a href="#" class="link-info" onclick="Stock.OpenHistory(this); return false;" data-id="' + params.data.id + '" title="Stock history"><i class="bi bi-clock-history fs-6"></i></a>';
    btn += ' <a href="#" class="link-light" onclick="Changelog.Open(this); return false;" data-id="' + params.data.id + '" title="Changelog"><i class="bi bi-journal-text fs-6"></i></a>';
    this.eGui.innerHTML = btn;
}

ActionCellRenderer.prototype.getGui = function () {
    return this.eGui;
}
// Function to handle the file change event
function handleFileChange(event, rowId) {
    if (event.target.files.length === 0) {
        toastr.error("Please select a file.", '', { positionClass: 'toast-top-center' });
        return;
    }
    let file = event.target.files[0]; // Get the selected file
    // Validate file size (2 MB = 2 * 1024 * 1024 bytes)
    var maxSize = 2 * 1024 * 1024; // 2 MB
    if (file.size > maxSize) {
        toastr.error("File size must not exceed 2 MB.", '', { positionClass: 'toast-top-center' });
        return;
    }
    // Validate file type
    var allowedTypes = ['image/jpeg', 'image/png', 'image/gif'];
    if (!allowedTypes.includes(file.type)) {
        $('#message').html('<p style="color: red;">Invalid file type. Only JPG, PNG, and GIF are allowed.</p>');
        return;
    }


    // Create FormData for uploading the file
    let formData = new FormData();
    formData.append('file', file);
    formData.append('id', rowId); // Include row ID or other relevant data

    // Send file to the server using Fetch API
    fetch(baseUrl + 'api/product/image', {
        method: 'POST',
        body: formData,
    })
        .then(response => response.json())
        .then(data => {
            if (data.success) {
                toastr.success("File uploaded successfully!", '', { positionClass: 'toast-top-center' });
                productGridAPI.applyTransaction({ update: [data.data] });
            }
            else {
                toastr.error(data.message, '', { positionClass: 'toast-top-center' });
            }

        })
        .catch(error => {
            toastr.error("Unexpected error", '', { positionClass: 'toast-top-center' });
        });

}
function ImageCellRenderer() { }

ImageCellRenderer.prototype.init = function (params) {
    this.params = params;
    let img = document.createElement('img');
    img.src = params.value == null ? "/img/default.jpg" : params.value;
    img.setAttribute('class', 'agimg');
    // Apply cursor pointer for hover effect
    img.style.cursor = 'pointer';

    // Create a hidden file input element
    let fileInput = document.createElement('input');
    fileInput.type = 'file';
    fileInput.style.display = 'none';
    fileInput.accept = 'image/*'; // Accept only image files
    if (params.data.enabled && Perm.has('Product.Edit')) {
        // Attach the change event to the separate function
        fileInput.addEventListener('change', (event) => handleFileChange(event, params.data.id));

        // Trigger file input click on image click
        img.addEventListener('click', function () {
            fileInput.click();
        });
    }
    img.title = "Click to Change";

    this.eGui = document.createElement('span');
    this.eGui.setAttribute('class', 'agimgSpanLogo');
    this.eGui.appendChild(img);

}
ImageCellRenderer.prototype.getGui = function () {
    return this.eGui;
}
function onCellClickedEvent(params) {
    $('#ProductUsageSelect').val(params.data.id);
    $('#ProductUsageSelect').trigger('change');
    //$('#UsageQuantity').focus();
}
const stockClassRules = {
    'sick-days-warning': (params) => params.data.currentStock < params.data.reorderLevel
};

// Extra Current Stock filter options that compare stock with the row's own reorder level.
// A filter option's predicate only receives the cell value, so filterValueGetter remembers the row:
// AG Grid calls it for a row immediately before evaluating that row's filter conditions.
let stockFilterRow = null;
function stockFilterValueGetter(params) {
    stockFilterRow = params.data;
    return params.data ? params.data.currentStock : null;
}
// Products without a reorder level are neither below nor at/above it
function compareStockWithReorderLevel(stock, below) {
    const data = stockFilterRow;
    if (!data || data.reorderLevel === null || data.reorderLevel === undefined || data.reorderLevel === '') return false;
    const current = Number(stock) || 0;
    const reorderLevel = Number(data.reorderLevel);
    return below ? current < reorderLevel : current >= reorderLevel;
}
const currentStockFilterParams = {
    filterOptions: [
        {
            displayKey: 'belowReorderLevel',
            displayName: 'Below Reorder Level',
            predicate: (_, cellValue) => compareStockWithReorderLevel(cellValue, true),
            numberOfInputs: 0,
        },
        {
            displayKey: 'atOrAboveReorderLevel',
            displayName: 'At/Above Reorder Level',
            predicate: (_, cellValue) => compareStockWithReorderLevel(cellValue, false),
            numberOfInputs: 0,
        },
        'equals', 'notEqual', 'lessThan', 'lessThanOrEqual', 'greaterThan', 'greaterThanOrEqual', 'inRange', 'blank', 'notBlank',
    ],
    defaultOption: 'equals',
};
var productGridAPIOptions = {

    // define grid columns
    columnDefs: [
        {
            headerName: 'Img', field: 'picturePath', headerTooltip: 'Image', cellRenderer: "imageCellRenderer"
        },
        {
            headerName: 'Name', field: 'name', wrapText: false, filter: 'agTextColumnFilter', headerTooltip: 'Name', editable: true
        },
        {
            headerName: 'ગુજરાતી નામ', field: 'gujaratiName', filter: 'agTextColumnFilter', headerTooltip: 'Gujarati Name', editable: true
        },
        {
            headerName: 'Company', field: 'company', filter: 'agTextColumnFilter', headerTooltip: 'Company', editable: true
        },
        {
            headerName: 'Description', field: 'description', filter: 'agTextColumnFilter', headerTooltip: 'Description', editable: true
        },
        {
            headerName: 'Size & Unit', field: 'sizeUnitTypeCode', filter: 'agTextColumnFilter', headerTooltip: 'Size & Unit', editable: false
        },
        {
            headerName: 'Order Bulk Name', field: 'orderBulkName', filter: 'agTextColumnFilter', headerTooltip: 'Order Bulk Name', editable: true
        },
        {
            headerName: 'Order Bulk Quantity', field: 'orderBulkQuantity', filter: 'agTextColumnFilter', headerTooltip: 'Order Bulk Quantity', editable: true
        },
        {
            // Not edited inline: changes go through the Adjust stock dialog so they carry a reason
            headerName: 'Current Stock', field: 'currentStock', filter: 'agNumberColumnFilter', headerTooltip: 'Stock (use the box icon to adjust)', editable: false
            , filterParams: currentStockFilterParams, filterValueGetter: stockFilterValueGetter
            , cellClassRules: stockClassRules
        },
        {
            headerName: 'Reorder Level',
            field: 'reorderLevel', filter: 'agNumberColumnFilter', headerTooltip: 'Reorder Level', editable: true
        },
        {
            headerName: 'Is Disposable?', field: 'disposable', filter: 'agTextColumnFilter', headerTooltip: 'Is Disposable', editable: true,
            cellEditor: 'agSelectCellEditor',
            cellEditorParams: {
                values: ['Yes', 'No'],
            },
            // Ensure display always stays "Yes"/"No"
            valueFormatter: params => {
                if (params.value === true || params.value === 'true' || params.value === 1 || params.value === 'Yes')
                    return 'Yes';
                return 'No';
            },
            // Normalize user input to always store "Yes"/"No"
            valueParser: params => {
                const val = params.newValue?.toString().trim().toLowerCase();
                return val === 'yes' || val === 'true' || val === '1' ? 'Yes' : 'No';
            }
        },
        {
            headerName: 'Storage', field: 'storage', filter: 'agTextColumnFilter', headerTooltip: 'Storage', editable: true
        },
        {
            // Edit as comma-separated names, e.g. "Electronics, Gadgets"; unknown names become new categories
            headerName: 'Category', field: 'category', filter: 'agTextColumnFilter', headerTooltip: 'Category (comma separated)', editable: true,
            valueFormatter: params => params.value || '-'
        },
        {
            headerName: '', field: 'id', headerTooltip: 'Action', pinned: 'right', suppressSizeToFit: true,
            cellRenderer: 'actionCellRenderer',
        }
    ],
    //sideBar: { toolPanels: ['columns', 'filters'] },
    //rowClassRules: {
    //    'sick-days-warning': function (params) {
    //        return params.data.currentStock < params.data.reorderLevel;
    //    },
    //},
    defaultColDef: {
        editable: false,
        sortable: true,
        resizable: true,
        flex: 1,
        minWidth: 50,
        wrapText: true,
        autoHeight: true,
        floatingFilter: true,
    },
    getRowStyle: params => {
        if (params.node.data.enabled == false) {
            return { background: '#2C2C2C' };
        }
    },
    onCellValueChanged: onCellValueChanged,
    animateRows: true,
    //rowSelection: {
    //    mode: 'singleRow',
    //},
    pagination: true,
    //paginationAutoPageSize: true,
    paginationPageSize: 200,
    onCellClicked: onCellClickedEvent,
    getRowId: params => {
        return params.data.id;
    },
    //suppressContextMenu: true,
    components: {
        actionCellRenderer: ActionCellRenderer,
        imageCellRenderer: ImageCellRenderer
    },
    autoSizeStrategy: {
        type: 'fitCellContents'
    },
    onGridReady: function (params) {
        //productGridAPI.sizeColumnsToFit();
        productGridAPI.autoSizeAllColumns();
        //const allColumnIds = [];
        //productGridAPIOptions.columnApi.getAllColumns().forEach((column) => {
        //    if (column.colId != 'id')
        //        allColumnIds.push(column.colId);
        //});
        //productGridAPIOptions.columnApi.autoSizeColumns(allColumnIds, false);
    },
    onStateUpdated: onStateUpdated,
    overlayLoadingTemplate:
        '<span class="ag-overlay-loading-center">Please wait while your products are loading</span>',
    overlayNoRowsTemplate:
        `<div class="text-center">
                <h5 class="text-center"><b>Product(s) will appear here.</b></h5>
            </div>`
};

function onCellValueChanged(event) {
    const id = event.data.id;
    let newValue = event.newValue;
    const oldValue = event.oldValue;
    const field = event.colDef.field;
    // Convert Yes/No to true/false for backend
    if (field === 'disposable') {
        newValue = (newValue === 'Yes' || newValue === true);
    }
    const request = { id, field, newValue };

    fetch(baseUrl + 'api/product/inlineedit', {
        method: 'POST',
        body: JSON.stringify(request),
        headers: {
            'Accept': 'application/json',
            'Content-Type': 'application/json'
        },
    })
        .then(response => response.json())
        .then(data => {
            const rowNode = productGridAPI.getRowNode(id);

            if (data.success) {
                toastr.success("Updated", '', { positionClass: 'toast-top-center' });
                // Fields like category return the value as stored (trimmed, de-duplicated, sorted); show that
                if (data.value !== undefined) {
                    restoreOldValue(rowNode, field, data.value);
                }
                productGridAPI.flashCells({ rowNodes: [rowNode] });
            } else {
                toastr.error(data.message || "Update failed", '', { positionClass: 'toast-top-center' });
                // ✅ Restore old value WITHOUT triggering onCellValueChanged
                restoreOldValue(rowNode, field, oldValue);
            }
        })
        .catch(error => {
            console.error('Error:', error);
            toastr.error("Network or server error", '', { positionClass: 'toast-top-center' });
            const rowNode = productGridAPI.getRowNode(id);
            restoreOldValue(rowNode, field, oldValue);
        });
}

// ✅ Helper function that restores value without retriggering AG Grid event
function restoreOldValue(rowNode, field, oldValue) {
    // Option 1 (recommended): directly mutate data and refresh
    rowNode.data[field] = oldValue;
    productGridAPI.refreshCells({ rowNodes: [rowNode], columns: [field] });

    // Option 2 (if transaction is preferred)
    // productGridAPI.applyTransactionAsync({ update: [rowNode.data] });
}


function onStateUpdated(event) {
    var state = productGridAPI.getState();
    localStorage.setItem("f840074316684a1d9074edcd72023fb3", JSON.stringify(state));
}
class Product {
    constructor(Id, Name, GujaratiName, Description, Size, UnitTypeCode, OrderBulkName, OrderBulkQuantity, ReorderLevel, IsDisposable, Company, StorageNames, CategoryNames) {
        this.Id = parseInt(Id);
        this.Name = Common.ParseValue(Name);
        this.GujaratiName = Common.ParseValue(GujaratiName);
        this.Description = Common.ParseValue(Description);
        this.Size = Size;
        this.UnitTypeCode = Common.ParseValue(UnitTypeCode);
        this.OrderBulkName = OrderBulkName;
        this.OrderBulkQuantity = OrderBulkQuantity;
        this.ReorderLevel = ReorderLevel;
        this.IsDisposable = IsDisposable;
        this.Company = Common.ParseValue(Company);
        //this.StorageId = StorageId;
        this.StorageNames = StorageNames;
        this.CategoryNames = CategoryNames || [];
    }
}
class ProductUsageModel {
    constructor(ProductId, Quantity, Buyer) {
        this.ProductId = ProductId;
        this.Quantity = Quantity
        this.Buyer = Buyer;
    }
}

class Common {

    static ParseValue(val) {
        if (val == null) return null;
        if (val == '') return null;
        return val.trim();
    }
    static calcDataTableHeight(decreaseTableHeight) {
        return ($(window).innerHeight() - 150) - decreaseTableHeight;
    };

    static OpenModal(mthis) {
        let id = $(mthis).data('id');
        let target = $(mthis).data('target');
        $('#' + target).modal('show');
        // Name suggestions come from the grid rows, so products added since page load are included
        let products = [];
        productGridAPI.forEachNode(rowNode => products.push(rowNode.data));
        fillProductNameSuggestions($('#' + target), products);
        if (id == 0) {
            $('#ModalTitle').html('Add Product');
            Common.BindValuesToProductForm(new Product(0, null, null, null, null, null, null, null, null, null));
        }
        else {
            $('#ModalTitle').html('Edit Product');
            Common.GetProductById(id);
        }
    }

    static DeleteProduct(mthis) {
        let id = $(mthis).data('id');
        if (confirm('Are you sure you want to delete this record?')) {
            fetch(baseUrl + 'api/product/delete/' + id, {
                method: 'DELETE',
                headers: {
                    //'Accept': 'application/json',
                    'Content-Type': 'application/json'
                },
            }).then(response => { return response.json() })
                .then(data => {
                    if (data.success) {
                        toastr.success("Deleted", '', { positionClass: 'toast-top-center' });
                        productGridAPI.applyTransaction({ remove: [data.data] });
                    }
                    else {
                        toastr.error(data.errors, '', { positionClass: 'toast-top-center' });
                    }
                })
                .catch(error => {
                    console.log(error);
                    toastr.success("Unexpected error", '', { positionClass: 'toast-top-center' });
                });
        }
    }
    static ResetGrid(mthis) {
        localStorage.removeItem('f840074316684a1d9074edcd72023fb3');
        window.location.reload();
    }
    static ApplyAGGrid() {
        var gridDiv = document.querySelector('#productsdata');
        var state = localStorage.getItem("f840074316684a1d9074edcd72023fb3");
        if (state) {
            productGridAPIOptions.initialState = JSON.parse(state);
        }
        // Inline editing needs Product.Edit
        if (!Perm.has('Product.Edit')) productGridAPIOptions.columnDefs.forEach(c => c.editable = false);
        productGridAPI = new agGrid.createGrid(gridDiv, productGridAPIOptions);
        productGridAPI.setGridOption("theme", agGrid.themeQuartz
            .withParams(
                {
                    backgroundColor: "#1e2838",
                    foregroundColor: "#FFFFFFCC",
                    browserColorScheme: "dark",
                },
                "dark-red",
            ));
        document.body.dataset.agThemeMode = "dark-red";

        fetch(baseUrl + 'api/products')
            .then((response) => response.json())
            .then(data => {
                //productGridAPI.setRowData(data);
                productGridAPI.setGridOption("rowData", data);
                Common.InitSelect2();
            })
            .catch(error => {
                productGridAPI.setGridOption("rowData", []);
                //productGridAPI.setRowData([])
                //toastr.error(error, '', {
                //    positionClass: 'toast-top-center'
                //});
            });

    }
    static OpenFilterModal(mthis) {
        $('#filterName').val("");
        $('#filterDescription').val("");
        $('#SaveFilterModal').modal('show');
    }
    static SaveFilter(mthis) {
        let filterData = productGridAPI.getState();
        let name = $('#filterName').val().trim();
        let description = $('#filterDescription').val().trim();

        // Reset previous error states
        $('#filterName').removeClass('is-invalid');

        // 1. Check if Name is required
        if (name == null || name === "") {
            alert("Filter Name is required.");
            return false;
        }
        // 2. Check if Name is max 50 characters
        else if (name.length > 50) {
            alert("Filter Name cannot exceed 50 characters.");
            return false;
        }
        if (description == null || description === "") {
            alert("Filter Description is required.");
            return false;
        }

        fetch(baseUrl + 'api/filter/save', {
            method: 'POST',
            body: JSON.stringify({
                code: 'Product',
                name: name,
                description: description,
                filterData: JSON.stringify(filterData)
            }),
            headers: {
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() })
            .then(data => {
                if (data.success) {
                    $('#SaveFilterModal').modal('hide');
                    toastr.success("Saved", '', { positionClass: 'toast-top-center' });
                    Common.GetDefaultFilters();
                }
                else {
                    toastr.error(data.errors, '', { positionClass: 'toast-top-center' });
                }
            })
            .catch(error => {
                console.log(error);
                toastr.success("Unexpected error", '', { positionClass: 'toast-top-center' });
            });

    }
    static ApplyFilter(mthis) {
        const selectedId = $(mthis).val();
        Common.UpdateDeleteFilterButton();
        if (selectedId) {
            const selectedObj = defaultFilters.find(f => f.id === Number(selectedId));

            if (selectedObj) {
                const state = JSON.parse(selectedObj.filterData);
                console.log("Applying manual state for:", selectedObj.name);

                // 1. Apply Column Sizing (if it exists in your state)
                if (state.columnSizing && state.columnSizing.columnSizingModel) {
                    productGridAPI.applyColumnState({
                        state: state.columnSizing.columnSizingModel,
                        applyOrder: true
                    });
                }

                // 2. Apply Column Order (if it exists)
                if (state.columnOrder && state.columnOrder.orderedColIds) {
                    productGridAPI.applyColumnState({
                        state: state.columnOrder.orderedColIds.map((colId, index) => ({
                            colId: colId,
                            pinned: null,
                            sort: null
                        })),
                        applyOrder: true
                    });
                }

                // 3. Apply Filters
                if (state.filter && state.filter.filterModel) {
                    productGridAPI.setFilterModel(state.filter.filterModel);
                }

                // 4. Apply Pagination
                //if (state.pagination) {
                //    productGridAPI.paginationSetPageSize(state.pagination.pageSize || 100);
                //    productGridAPI.paginationGoToPage(state.pagination.page || 0);
                //}
            }
        }
        else {
            productGridAPI.setFilterModel(null);
            productGridAPI.refreshHeader();
        }
    }
    static BindValuesToProductForm(model) {
        $('#ProductErrorSection').empty();
        $('#Id').val(model.Id);
        $('#Name').val(model.Name);
        $('#GujaratiName').val(model.GujaratiName);
        $('#Description').val(model.Description);
        $('#Size').val(model.Size);
        //$('#OrderBulkName').val(model.OrderBulkName);
        $('#OrderBulkQuantity').val(model.OrderBulkQuantity);
        $('#UnitTypeCode').val(model.UnitTypeCode);
        $('#ReorderLevel').val(model.ReorderLevel);
        $('#IsDisposable').prop("checked", model.IsDisposable);
        $('#Company').val(model.Company);
        if (model.OrderBulkName != null) {
            $('#OrderBulkName').val(model.OrderBulkName).trigger('change');
        }
        else {
            $('#OrderBulkName').val('').trigger('change');
        }
        if (model.StorageNames != null) {
            $('#StorageNames').val(model.StorageNames.split(',')).trigger('change');
        }
        else {
            $('#StorageNames').val('').trigger('change');
        }
        // Options come from AJAX, so the selected ones must be added before they can be selected
        let $categories = $('#CategoryNames').empty();
        model.CategoryNames.forEach(name => $categories.append(new Option(name, name, true, true)));
        $categories.trigger('change');
    }

    static init() {
        $('#productsdata').height(Common.calcDataTableHeight(27));
        // Typing an English name fills the Gujarati name and vice versa (see js/transliterate.js)
        initNameTransliteration($('#AddEditProduct'), '#Name', '#GujaratiName');
    }

    static async SaveProduct(mthis) {
        $('#ProductErrorSection').empty();
        let Id = $('#Id').val();
        let Name = $('#Name').val();
        let GujaratiName = $('#GujaratiName').val();
        let Description = $('#Description').val();
        let Size = $('#Size').val();
        let UnitTypeCode = $('#UnitTypeCode').val();
        let OrderBulkName = $('#OrderBulkName option:selected').val();
        let OrderBulkQuantity = $('#OrderBulkQuantity').val();
        let ReorderLevel = $('#ReorderLevel').val();
        let IsDisposable = $('#IsDisposable').is(':checked');
        let Company = $('#Company').val();
        let StorageNames = $('#StorageNames option:selected').toArray().map(item => item.text).join();
        let CategoryNames = $('#CategoryNames').val() || [];
        let product = new Product(Id, Name, GujaratiName, Description, Size, UnitTypeCode, OrderBulkName, OrderBulkQuantity, ReorderLevel, IsDisposable, Company, StorageNames, CategoryNames);

        var response = await fetch(baseUrl + 'api/product/save', {
            method: 'POST',
            body: JSON.stringify(product),
            headers: {
                //'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });

        if (response.status > 399 && response.status < 500) {
            if (response != null) {
                var errorHtml = "";
                $.each(response.errors, function (index, element) {
                    errorHtml += element[0] + '<br/>';
                });
                $('#ProductErrorSection').html(errorHtml);
            }
        }
        if (response.success) {
            toastr.success("Product Saved", '', { positionClass: 'toast-top-center' });
            let target = $(mthis).data('target');
            $('#' + target).modal('hide');
            if (Id == 0) {
                productGridAPI.applyTransaction({ add: [response.data] });//addIndex
            }
            else {
                productGridAPI.applyTransaction({ update: [response.data] });
            }
            let rowNode = productGridAPI.getRowNode(response.data.id);
            productGridAPI.flashCells({ rowNodes: [rowNode] });
            $("#ProductUsageSelect").select2('destroy').empty();
            setTimeout(function () {
                Common.InitSelect2();
            }, 1000);
        }
    }
    static async GetProductById(id) {
        await fetch(baseUrl + 'api/product/byid/' + id, {
            method: 'GET',
            headers: {
                //'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() })
            .then(data => {
                Common.BindValuesToProductForm(new Product(data.id, data.name, data.gujaratiName, data.description, data.size, data.unitTypeCode, data.orderBulkName, data.orderBulkQuantity, data.reorderLevel, data.isDisposable, data.company, data.storageIds, (data.categories || []).map(c => c.name)));
            })
            .catch(error => {
                console.log(error);
                toastr.success("Unexpected error", '', { positionClass: 'toast-top-center' });
            });
    }

    static BindSelectData() {
        var result = [];
        result.push({ id: '', text: '' });
        //productGridAPI.setGridOption("rows", data);
        productGridAPI.forEachNode((rowNode, index) => {
            result.push({ id: rowNode.data.id, text: rowNode.data.name });
        });
        return result;
    }
    static async InitSelect2() {
        $('#ProductUsageSelect').select2({
            placeholder: 'Search Product',
            //minimumInputLength: 1,
            //maximumSelectionLength: 1,
            //minimumResultsForSearch: 10,
            theme: "bootstrap4",
            data: Common.BindSelectData(),
            closeOnSelect: true,
            //allowClear: true
        });
        $('#BuyersSelect').select2({
            placeholder: 'Search Buyer',
            theme: "bootstrap4",
            closeOnSelect: true,
            tags: true
        });
        $('#StorageNames').select2({
            dropdownParent: $('#AddEditProduct'),
            placeholder: 'Search Storage',
            //theme: "bootstrap4",
            closeOnSelect: true,
            tags: true
        });
        $('#OrderBulkName').select2({
            dropdownParent: $('#AddEditProduct'),
            placeholder: 'Search OrderBulkName',
            //theme: "bootstrap4",
            closeOnSelect: true,
            tags: true,
            maximumSelectionLength: 1
        });
        initCategorySelect2($('#CategoryNames'), $('#AddEditProduct'));

        //$(document).on('select2:open', () => {
        //    document.querySelector('.select2-search__field').focus();
        //});

    }

    static async UseProduct(mthis) {
        let productId = $('#ProductUsageSelect').val();
        let quantity = $('#UsageQuantity').val();
        let Buyer = $('#BuyersSelect').val();
        var productUsageModel = new ProductUsageModel(productId[0], quantity, Buyer);
        var response = await fetch(baseUrl + 'api/product/usage', {
            method: 'POST',
            body: JSON.stringify(productUsageModel),
            headers: {
                'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });
        if (response.status > 399 && response.status < 500) {
            if (response != null) {
                var errorHtml = "";
                $.each(response.errors, function (index, element) {
                    errorHtml += element[0] + '.';
                });
                toastr.error(errorHtml, '', { positionClass: 'toast-top-center' });
            }
        }
        if (response.success) {
            toastr.success("Saved", '', { positionClass: 'toast-top-center' });
            productGridAPI.applyTransaction({ update: [response.data] });
            let rowNode = productGridAPI.getRowNode(response.data.id);
            productGridAPI.flashCells({ rowNodes: [rowNode] });

            $('#ProductUsageSelect').val('').trigger('change');
            $('#UsageQuantity').val('');
            $('#BuyersSelect').val('').trigger('change');
            $('#ProductUsageSelect').select2('open');
            $('.select2-search__field').focus();
        }
        if (response.success == false) {

            toastr.error(response.errors, '', { positionClass: 'toast-top-center' });
        }
    }

    static async ExportToExcel() {
        exportGridToExcel(productGridAPI, 'Products.xlsx', { sheetName: 'Products', excludeColIds: ['picturePath'] });
    }

    static Search(mthis) {
        var search = $(mthis).val();
        productGridAPI.setGridOption(
            "quickFilterText",
            search,
        );

    }
    static GetDefaultFilters() {
        return fetch(baseUrl + 'api/filters/Product')
            .then((response) => response.json())
            .then(data => {
                defaultFilters = data;
                const $dropdown = $('#defaultFilterSelect');

                $dropdown.empty().append('<option value="" title="It clear the filter.">Default Filter</option>');

                defaultFilters.forEach(item => {
                    $dropdown.append(`<option value="${item.id}" title="${item.description}">${item.name}</option>`);
                });
                Common.UpdateDeleteFilterButton();
            })
            .catch(error => {

            });
    }

    // "Default Filter" (empty value) is not a saved filter and can't be deleted
    static UpdateDeleteFilterButton() {
        $('#deleteFilterBtn').prop('disabled', !$('#defaultFilterSelect').val());
    }

    static async DeleteFilter() {
        const $dropdown = $('#defaultFilterSelect');
        const selectedId = $dropdown.val();
        if (!selectedId) {
            toastr.warning("Default Filter cannot be deleted.", '', { positionClass: 'toast-top-center' });
            return;
        }
        const name = $dropdown.find('option:selected').text();
        if (!confirm(`Are you sure you want to delete the filter "${name}"?`)) {
            return;
        }

        try {
            const response = await fetch(baseUrl + 'api/filter/delete/' + selectedId, { method: 'DELETE' });
            const data = await response.json().catch(() => ({}));
            if (response.ok && data.success) {
                toastr.success("Filter deleted", '', { positionClass: 'toast-top-center' });
                // Rebuilding the dropdown selects "Default Filter"; apply it so the grid's filter is cleared too
                await Common.GetDefaultFilters();
                Common.ApplyFilter($dropdown);
            }
            else {
                toastr.error((data.errors && data.errors.join(', ')) || "Delete failed", '', { positionClass: 'toast-top-center' });
            }
        }
        catch (error) {
            console.log(error);
            toastr.error("Network or server error", '', { positionClass: 'toast-top-center' });
        }
    }
}

// Stock adjust / history / reset dialogs (Views/Product/_StockModals.cshtml)
let stockHistoryGridAPI;
class Stock {
    static #toast(message, isError) {
        const text = Array.isArray(message) ? message.join(' ') : message;
        (isError ? toastr.error : toastr.success)(text, '', { positionClass: 'toast-top-center' });
    }

    static async #post(url, body) {
        const response = await fetch(baseUrl + url, {
            method: 'POST',
            body: JSON.stringify(body),
            headers: { 'Accept': 'application/json', 'Content-Type': 'application/json' },
        });
        const data = await response.json().catch(() => ({}));
        if (!response.ok && !data.errors) {
            data.errors = [response.status === 403 ? 'You do not have permission for this.' : 'Unexpected error'];
        }
        return data;
    }

    static OpenAdjust(mthis) {
        const row = productGridAPI.getRowNode($(mthis).data('id')).data;
        $('#AdjustStockErrorSection').empty();
        $('#AdjustStockProductId').val(row.id);
        $('#AdjustStockProductName').text(row.name);
        $('#AdjustStockCurrent').val(row.currentStock);
        $('#AdjustStockNew').val(row.currentStock);
        $('#AdjustStockReason').val('');
        $('#AdjustStockNote').val('');
        $('#AdjustStockDifference').text('');
        $('#AdjustStockModal').modal('show');
        setTimeout(() => $('#AdjustStockNew').trigger('focus').trigger('select'), 300);
    }

    static ShowDifference() {
        const current = parseFloat($('#AdjustStockCurrent').val()) || 0;
        const value = parseFloat($('#AdjustStockNew').val());
        if (isNaN(value)) { $('#AdjustStockDifference').text(''); return; }
        const diff = Math.round((value - current) * 100) / 100;
        $('#AdjustStockDifference').text(diff === 0 ? 'No change' : (diff > 0 ? '+' : '') + diff);
    }

    static async SaveAdjust(mthis) {
        const productId = parseInt($('#AdjustStockProductId').val());
        const newQuantity = $('#AdjustStockNew').val();
        const reason = $('#AdjustStockReason').val();
        const note = $('#AdjustStockNote').val();
        $('#AdjustStockErrorSection').empty();
        if (newQuantity === '' || parseFloat(newQuantity) < 0) {
            $('#AdjustStockErrorSection').text('New stock must be 0 or more.');
            return;
        }
        if (!reason) {
            $('#AdjustStockErrorSection').text('Select a reason.');
            return;
        }
        $(mthis).prop('disabled', true);
        try {
            const data = await Stock.#post('api/inventory/adjust', { productId, newQuantity: parseFloat(newQuantity), reason, note });
            if (data.success) {
                const rowNode = productGridAPI.getRowNode(productId);
                restoreOldValue(rowNode, 'currentStock', data.currentStock);
                productGridAPI.flashCells({ rowNodes: [rowNode], columns: ['currentStock'] });
                $('#AdjustStockModal').modal('hide');
                Stock.#toast(data.changed ? 'Stock updated' : 'Stock unchanged');
            }
            else {
                $('#AdjustStockErrorSection').text((data.errors || ['Update failed']).join(' '));
            }
        }
        catch (error) {
            console.log(error);
            $('#AdjustStockErrorSection').text('Network or server error');
        }
        finally {
            $(mthis).prop('disabled', false);
        }
    }

    static OpenHistory(mthis) {
        const row = productGridAPI.getRowNode($(mthis).data('id')).data;
        $('#StockHistoryProductName').text(row.name);
        $('#StockHistoryModal').data('productId', row.id).modal('show');
    }

    static async #loadHistory(productId) {
        if (!stockHistoryGridAPI) {
            stockHistoryGridAPI = agGrid.createGrid(document.querySelector('#StockHistoryGrid'), {
                columnDefs: [
                    {
                        headerName: 'Date', field: 'modifiedAt', minWidth: 160, sort: 'desc',
                        valueFormatter: p => p.value ? moment(p.value).format('DD-MMM-YYYY hh:mm A') : ''
                    },
                    {
                        headerName: 'Change', field: 'change', minWidth: 90,
                        valueFormatter: p => p.value == null ? '' : (p.value > 0 ? '+' : '') + Math.round(p.value * 100) / 100,
                        cellStyle: p => p.value == null ? null : { color: p.value < 0 ? '#ff6b6b' : '#51cf66' }
                    },
                    { headerName: 'Balance', field: 'balance', minWidth: 90, valueFormatter: p => p.value == null ? '' : Math.round(p.value * 100) / 100 },
                    { headerName: 'Description', field: 'description', flex: 2, minWidth: 200, wrapText: true, autoHeight: true },
                    { headerName: 'User', field: 'user', minWidth: 110 },
                ],
                defaultColDef: { sortable: true, resizable: true, filter: true, flex: 1 },
                overlayNoRowsTemplate: '<span>No stock history for this product.</span>',
                theme: agGrid.themeQuartz.withParams({
                    backgroundColor: "#1e2838",
                    foregroundColor: "#FFFFFFCC",
                    browserColorScheme: "dark",
                }, "dark-red"),
            });
        }
        stockHistoryGridAPI.setGridOption('rowData', []);
        stockHistoryGridAPI.setGridOption('loading', true);
        try {
            const response = await fetch(baseUrl + 'api/inventory/history/' + productId);
            stockHistoryGridAPI.setGridOption('rowData', response.ok ? await response.json() : []);
            if (!response.ok) Stock.#toast('Could not load stock history', true);
        }
        catch (error) {
            console.log(error);
            Stock.#toast('Network or server error', true);
        }
        finally {
            stockHistoryGridAPI.setGridOption('loading', false);
        }
    }

    static OpenReset() {
        $('#ResetStockErrorSection').empty();
        $('#ResetStockNote').val('');
        $('#ResetStockConfirm').val('');
        $('#ResetStockModal').modal('show');
    }

    static async ResetAll(mthis) {
        $('#ResetStockErrorSection').empty();
        if ($('#ResetStockConfirm').val().trim() !== 'RESET') {
            $('#ResetStockErrorSection').text('Type RESET to confirm.');
            return;
        }
        $(mthis).prop('disabled', true);
        try {
            const data = await Stock.#post('api/inventory/reset-all', { confirm: 'RESET', note: $('#ResetStockNote').val() });
            if (data.success) {
                $('#ResetStockModal').modal('hide');
                Stock.#toast(`Stock reset for ${data.count} product(s). Backup: ${data.backup}`);
                const products = await fetch(baseUrl + 'api/products').then(r => r.json());
                productGridAPI.setGridOption('rowData', products);
            }
            else {
                $('#ResetStockErrorSection').text((data.errors || ['Reset failed']).join(' '));
            }
        }
        catch (error) {
            console.log(error);
            $('#ResetStockErrorSection').text('Network or server error');
        }
        finally {
            $(mthis).prop('disabled', false);
        }
    }

    static init() {
        $('#AdjustStockNew').on('input', Stock.ShowDifference);
        $('#AdjustStockNew').on('keydown', e => { if (e.key === 'Enter') $('#AdjustStockReason').trigger('focus'); });
        // The grid needs a visible container to size itself, so load once the dialog is open
        $('#StockHistoryModal').on('shown.bs.modal', function () {
            Stock.#loadHistory($(this).data('productId'));
        });
    }
}

jQuery(document).ready(function () {
    Stock.init();
    Common.init();
    Common.ApplyAGGrid();
    Common.GetDefaultFilters();
});

// Changelog dialog (Views/Product/_StockModals.cshtml): one row per save, every change as "field: old ⇒ new"
class Changelog {
    static entries = [];
    static KIND_BADGE = { Created: 'bg-success', Updated: 'bg-primary', Deleted: 'bg-danger', Restored: 'bg-info text-dark', Stock: 'bg-warning text-dark' };

    static async Open(mthis) {
        const id = $(mthis).data('id');
        const row = productGridAPI.getRowNode(String(id)) || productGridAPI.getRowNode(id);
        $('#ChangelogProductName').text(row ? row.data.name : '#' + id);
        $('#ChangelogTable tbody').empty().append($('<tr>').append($('<td colspan="4" class="text-center text-white-50">').text('Loading…')));
        $('#ChangelogEmpty').addClass('d-none');
        $('#ChangelogSince').text('');
        $('#ChangelogAll').prop('checked', true);
        $('#ChangelogModal').modal('show');
        try {
            const response = await fetch(baseUrl + 'api/product/' + encodeURIComponent(id) + '/changelog', { headers: { 'Accept': 'application/json' } });
            if (!response.ok) throw new Error('HTTP ' + response.status);
            const data = await response.json();
            Changelog.entries = data.entries || [];
            if (data.auditSince) {
                $('#ChangelogSince').text('Product detail changes are recorded since ' + moment.utc(data.auditSince).local().format('DD-MMM-YYYY') + '; stock changes include older history.');
            }
            Changelog.Render();
        } catch (e) {
            console.log('err:', e);
            $('#ChangelogTable tbody').empty();
            toastr.error('Could not load the changelog', '', { positionClass: 'toast-top-center' });
        }
    }

    static Render() {
        const filter = $('input[name="ChangelogFilter"]:checked').val();
        const body = $('#ChangelogTable tbody').empty();
        const rows = Changelog.entries.filter(e => {
            const hasStock = e.changes.some(c => c.field === 'Stock');
            const hasDetails = e.changes.some(c => c.field !== 'Stock') || e.kind === 'Created' || e.kind === 'Deleted';
            return filter === 'stock' ? hasStock : filter === 'details' ? hasDetails : true;
        });
        $('#ChangelogEmpty').toggleClass('d-none', rows.length > 0);
        rows.forEach(e => {
            const changes = $('<td>');
            if (e.note) changes.append($('<div class="small text-white-50 mb-1">').text(e.note));
            if (e.changes.length === 0) changes.append($('<span class="chg-empty">').text(e.kind === 'Deleted' ? 'Product deleted' : 'No field details'));
            e.changes.forEach(c => {
                const line = $('<div>').append($('<span class="chg-field">').text(c.field + ': '));
                // A created product has only new values: show them without an arrow
                if (e.kind !== 'Created' || c.field === 'Stock') {
                    line.append(c.old == null || c.old === '' ? $('<span class="chg-empty">').text('(empty)') : $('<span class="chg-old">').text(c.old));
                    line.append($('<span class="chg-arrow">').text('⇒'));
                }
                line.append(c.new == null || c.new === '' ? $('<span class="chg-empty">').text('(empty)') : $('<span class="chg-new">').text(c.new));
                changes.append(line);
            });
            body.append($('<tr>')
                .append($('<td class="text-nowrap">').text(e.timestamp ? moment.utc(e.timestamp).local().format('DD-MMM-YYYY hh:mm:ss A') : '—'))
                .append($('<td>').text(e.user || '—'))
                .append($('<td>').append($('<span>').addClass('badge ' + (Changelog.KIND_BADGE[e.kind] || 'bg-secondary')).text(e.kind)))
                .append(changes));
        });
    }
}
$(document).on('change', 'input[name="ChangelogFilter"]', () => Changelog.Render());
