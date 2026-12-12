import test from "node:test";
import assert from "node:assert/strict";
import {waveformPeaks,compressWaveform,audioTime,waveformPaths} from "../Q.Sock.Server/wwwroot/js/chat/thread/voice-waveform.js";
import {groupMessages} from "../Q.Sock.Server/wwwroot/js/chat/thread/message-groups.js";

test("voice waveform handles short, silent and stereo samples",()=>{
    assert.equal(waveformPeaks([new Float32Array(2)]).length,64);
    assert.ok(waveformPeaks([new Float32Array(2)]).every(x=>Number.isFinite(x)&&x>=.1&&x<=1));
    const peaks=waveformPeaks([new Float32Array(128),new Float32Array(128).fill(.6)]);
    assert.ok(peaks.every(x=>x===1));
    assert.deepEqual(compressWaveform([.1,.8,.2,.9],2),[.8,.9]);
    assert.deepEqual(compressWaveform([.2],3),[.2,.2,.2]);
    assert.equal(audioTime(Infinity),"0:00");assert.equal(audioTime(65.8),"1:05");
});
test("groups respect chronological, sender, day, unread and contextual boundaries",()=>{
    const m=(id,minute,extra={})=>({id,senderId:"a",sentAtUtc:new Date(Date.UTC(2026,0,1,0,minute)).toISOString(),...extra});
    const rows=groupMessages([m("1",0),m("2",1),m("3",2,{replyTo:{id:"1"}}),m("4",3),m("5",4),m("6",11),m("7",10)],"5",x=>x.slice(0,10));
    assert.deepEqual(rows.map(x=>x.grouped),[false,true,false,false,false,false,false]);
    assert.equal(rows[4].unread,true);
});

import {participantUserId,directCallStatus} from "../Q.Sock.Server/wwwroot/js/chat/call/call-state.js";
test("normalizes compact and canonical LiveKit user identities",()=>{
    const id="aabbccdd-1234-5678-90ab-0123456789ab";
    assert.equal(participantUserId(id.replaceAll("-","")+":session"),id);
    assert.equal(participantUserId(id.toUpperCase()),id);
    assert.equal(participantUserId("bad"),null);
});
test("private call distinguishes waiting, duration and reconnecting",()=>{
    assert.equal(directCallStatus("connected",false,null,0),"Ожидание собеседника…");
    assert.equal(directCallStatus("connected",true,0,65000),"1:05");
    assert.equal(directCallStatus("connected",false,0,65000),"Собеседник отключился");
    assert.equal(directCallStatus("reconnecting",true,0,65000),"Переподключение…");
});

import {shouldCompressPhoto} from "../Q.Sock.Server/wwwroot/js/chat/thread/draft-attachments.js";
test("never flatten potentially animated image formats into JPEG",()=>{
    for(const mime of ["image/gif","image/webp","image/avif"])assert.equal(shouldCompressPhoto("image",mime,false),false);
    assert.equal(shouldCompressPhoto("image","image/png",false),true);
    assert.equal(shouldCompressPhoto("image","image/jpeg",true),false);
    assert.equal(shouldCompressPhoto("file","image/png",false),false);
});

test("voice progress paints completed bars directly and handles seeking",()=>{
    const bars=[.2,.4,.6,.8];
    const all=waveformPaths(bars,0).unplayed;
    const half=waveformPaths(bars,.5);
    assert.equal(half.played.split("M").length-1,2);
    assert.equal(half.unplayed.split("M").length-1,2);
    assert.equal(half.played+" "+half.unplayed,all);
    assert.deepEqual(waveformPaths(bars,1),{played:all,unplayed:""});
    assert.deepEqual(waveformPaths(bars,-1),{played:"",unplayed:all});
    assert.deepEqual(waveformPaths(bars,Infinity),{played:"",unplayed:all});
    assert.deepEqual(waveformPaths(bars,2),{played:all,unplayed:""});
    assert.deepEqual(waveformPaths([],0.5),{played:"",unplayed:""});
});
