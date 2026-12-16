let repoGridAPI;
const columnDefs = [];

var repoGridOptions = {
    columnDefs: columnDefs,
    defaultColDef: {
        editable: false,
        sortable: true,
        filter: true,
        resizable: true,
        flex: 1,
        minWidth: 50,
    },
    onGridReady: function (params) {
        const allColumnIds = [];
        repoGridAPI.getAllGridColumns().forEach((column) => {
            allColumnIds.push(column.getColId());
        });
        repoGridAPI.autoSizeColumns(allColumnIds, false);
    },
    pagination: true,
    paginationAutoPageSize: true,
    animateRows: true,
};
class Report {
    static async ApplyAGGrid() {
        // Strip quoted text so a keyword inside a string literal doesn't count
        const sql = ($("#query").val() || "").replace(/'[^']*'|"[^"]*"/g, "");
        if (/\b(insert|update|delete|replace|upsert|create|alter|drop|pragma|vacuum|attach|detach|reindex)\b/i.test(sql)
            && !confirm("This query can change data. A backup is taken first, but the change applies immediately.\n\nRun it?")) {
            return;
        }

        $("#resultGrid").empty();

        let res = await this.#getQueryResult();
        let data = JSON.parse(res);

        var gridDiv = document.querySelector("#resultGrid");

        repoGridAPI = createAppGrid(gridDiv, repoGridOptions);
        this.#dynamicallyConfigureColumnsFromObject(data[0], repoGridOptions);
        repoGridAPI.setGridOption("rowData", data);
    }
    static #dynamicallyConfigureColumnsFromObject(anObject, repoGridOptions) {
        const colDefs = repoGridAPI.getColumnDefs();
        colDefs.length = 0;
        const keys = Object.keys(anObject ?? {});
        keys.forEach((key) =>
            colDefs.push({ field: key, headerName: key })
        );
        repoGridAPI.setGridOption('columnDefs', colDefs);
    }
    static DownloadExcel() {
        exportGridToExcel(repoGridAPI, 'Result.xlsx', { sheetName: 'Result' });
    }
    static async #getQueryResult() {
        var query = $("#query").val();
        return await fetch(
            baseUrl + "report/fa9f3be62c748689d5b041dadf4ccf9?query=", {
            method: "POST",
            body: JSON.stringify(query),
            headers: {
                Accept: "application/json",
                "Content-Type": "application/json",
            },
        }
        ).then((response) => {
            return response.json();
        });
    }
}
jQuery(document).ready(async function () {
    $("#query").keydown(function (e) {
        if (e.ctrlKey && e.keyCode == 13) {
            $("#run").click();
        }
    });
});
