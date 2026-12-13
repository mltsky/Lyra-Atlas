package com.htpcplayer.remote.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import com.htpcplayer.remote.ui.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.htpcplayer.remote.R
import com.htpcplayer.remote.ui.corner
import com.htpcplayer.remote.ui.Pal
import com.htpcplayer.remote.ui.RemoteViewModel

private val buttonShape = RoundedCornerShape(6.dp)

/** Pairing: find the PC (or type its address), then type the code it shows. */
@Composable
fun ConnectScreen(vm: RemoteViewModel) {
    val found by vm.found.collectAsStateWithLifecycle()
    val scanning by vm.scanning.collectAsStateWithLifecycle()
    val pairing by vm.pairing.collectAsStateWithLifecycle()
    val linkError by vm.linkError.collectAsStateWithLifecycle()

    var host by remember { mutableStateOf(vm.prefs.host) }
    var port by remember { mutableStateOf(vm.prefs.port.toString()) }
    var code by remember { mutableStateOf("") }
    var error by remember { mutableStateOf("") }

    LaunchedEffect(Unit) { vm.scan() }
    LaunchedEffect(found) {
        // one PC found: it is the one
        if (host.isEmpty() && found.size == 1) {
            host = found[0].host
            port = found[0].port.toString()
        }
    }

    val fieldColors = OutlinedTextFieldDefaults.colors(
        focusedBorderColor = Pal.Modern,
        unfocusedBorderColor = Pal.Line,
        focusedLabelColor = Pal.Modern,
        unfocusedLabelColor = Pal.Dim,
        cursorColor = Pal.Modern,
        focusedTextColor = Pal.Text,
        unfocusedTextColor = Pal.Text,
    )

    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(horizontal = 22.dp, vertical = 18.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        Text(stringResource(R.string.connect_title), color = Pal.Text, fontSize = 26.sp, fontWeight = FontWeight.SemiBold)
        Text(stringResource(R.string.connect_steps), color = Pal.Secondary, fontSize = 15.sp)
        if (linkError.isNotEmpty()) Text(linkError, color = Pal.Danger, fontSize = 14.sp)

        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.connect_found), color = Pal.Modern, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
            if (scanning) CircularProgressIndicator(Modifier.size(18.dp), color = Pal.Modern, strokeWidth = 2.dp)
            else Text(
                stringResource(R.string.connect_scan_again),
                color = Pal.Modern,
                fontSize = 14.sp,
                modifier = Modifier.clickable { vm.scan() }.padding(6.dp),
            )
        }
        if (found.isEmpty() && !scanning) {
            Text(stringResource(R.string.connect_none_found), color = Pal.Dim, fontSize = 14.sp)
        }
        for (pc in found) {
            val chosen = pc.host == host
            Row(
                Modifier
                    .fillMaxWidth()
                    .background(if (chosen) Pal.Modern.copy(alpha = 0.14f) else Pal.Panel, RoundedCornerShape(corner(6.dp)))
                    .clickable {
                        host = pc.host
                        port = pc.port.toString()
                    }
                    .padding(14.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(Icons.Rounded.Computer, null, tint = if (chosen) Pal.Modern else Pal.Secondary)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text(pc.name, color = Pal.Text, fontSize = 16.sp)
                    Text(
                        "${pc.host}:${pc.port}" + if (pc.pairing) " · " + stringResource(R.string.connect_showing_code) else "",
                        color = Pal.Dim,
                        fontSize = 13.sp,
                    )
                }
            }
        }

        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            OutlinedTextField(
                value = host,
                onValueChange = { host = it.trim() },
                label = { Text(stringResource(R.string.connect_address)) },
                singleLine = true,
                colors = fieldColors,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                modifier = Modifier.weight(1f),
            )
            OutlinedTextField(
                value = port,
                onValueChange = { port = it.filter { c -> c.isDigit() }.take(5) },
                label = { Text(stringResource(R.string.connect_port)) },
                singleLine = true,
                colors = fieldColors,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                modifier = Modifier.width(100.dp),
            )
        }
        OutlinedTextField(
            value = code,
            onValueChange = { code = it.filter { c -> c.isDigit() }.take(6) },
            label = { Text(stringResource(R.string.connect_code)) },
            singleLine = true,
            colors = fieldColors,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
            textStyle = androidx.compose.ui.text.TextStyle(fontSize = 24.sp, letterSpacing = 6.sp, color = Pal.Text),
            modifier = Modifier.fillMaxWidth(),
        )
        if (error.isNotEmpty()) Text(error, color = Pal.Danger, fontSize = 14.sp)

        Button(
            onClick = {
                error = ""
                vm.pair(host, port.toIntOrNull() ?: 8977, code) { error = it }
            },
            enabled = host.isNotEmpty() && code.length == 6 && !pairing,
            shape = buttonShape,
            colors = ButtonDefaults.buttonColors(containerColor = Pal.Modern),
            modifier = Modifier.fillMaxWidth().height(52.dp),
        ) {
            if (pairing) CircularProgressIndicator(Modifier.size(20.dp), color = Pal.Text, strokeWidth = 2.dp)
            else Text(stringResource(R.string.connect_pair), fontSize = 16.sp)
        }
        OutlinedButton(
            onClick = { vm.scan() },
            shape = buttonShape,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Text(stringResource(R.string.connect_scan_again), color = Pal.Secondary)
        }
        Spacer(Modifier.height(8.dp))
        Text(stringResource(R.string.connect_firewall), color = Pal.Dim, fontSize = 13.sp)
    }
}
