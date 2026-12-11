package com.bloodlink.app

import android.content.Context
import android.graphics.Rect
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputEditText
import com.google.android.material.textfield.TextInputLayout

internal fun Context.dropdownAdapter(items: List<String>) = ArrayAdapter(this, android.R.layout.simple_dropdown_item_1line, items)

internal fun fieldValid(view: EditText, valid: Boolean, message: String): Boolean {
    ((view.parent as? android.view.View)?.parent as? TextInputLayout)?.error = if (valid) null else message
    return valid
}

internal fun locationLabel(area: String?, city: String?): String? =
    listOfNotNull(area?.takeIf(String::isNotBlank), city?.takeIf(String::isNotBlank)).distinct()
        .takeIf { it.isNotEmpty() }?.joinToString(", ")

internal fun Context.searchOptions(title: String, hint: String, options: List<String>, choose: (Int) -> Unit) {
    val search = TextInputEditText(this).apply { setSingleLine(true) }
    val input = TextInputLayout(this).apply { this.hint = hint; addView(search) }
    val items = ListView(this)
    val empty = TextView(this).apply { text = "No matching results" }
    val content = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        val margin = (20 * resources.displayMetrics.density).toInt()
        setPadding(margin, margin / 2, margin, 0)
        addView(input)
        addView(empty)
        val screen = Rect()
        rootView.getWindowVisibleDisplayFrame(screen)
        val height = if (screen.height() > 0) screen.height() else resources.displayMetrics.heightPixels
        addView(items, ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, height / 3))
    }
    val dialog = MaterialAlertDialogBuilder(this).setTitle(title).setView(content)
        .setNegativeButton("Cancel", null).create()
    fun applyFilter(query: String) {
        val filtered = options.indices.filter { options[it].contains(query.trim(), ignoreCase = true) }
        items.adapter = dropdownAdapter(filtered.map(options::get))
        empty.isVisible = filtered.isEmpty()
        items.setOnItemClickListener { _, _, position, _ ->
            dialog.dismiss()
            choose(filtered[position])
        }
    }
    applyFilter("")
    search.doAfterTextChanged { applyFilter(it.toString()) }
    content.isFocusableInTouchMode = true
    content.requestFocus()
    dialog.show()
}
