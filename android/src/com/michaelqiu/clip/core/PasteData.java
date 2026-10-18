package com.michaelqiu.clip.core;

public final class PasteData {
    public long id;
    public String appInstanceId;
    public boolean favorite;
    public PasteItem item;
    public int pasteType;
    public String source;
    public long size;
    public String hash;
    public long createTime;
    public String searchContent;
    public boolean remote;

    public PasteData(long id, PasteItem item, int pasteType) {
        this.id = id;
        this.item = item;
        this.pasteType = pasteType;
        this.hash = item.hash;
        this.size = item.size;
        this.createTime = System.currentTimeMillis();
        this.appInstanceId = DeviceIdentity.appInstanceId();
    }

    public boolean isFileType() {
        return pasteType == PasteType.FILE || pasteType == PasteType.IMAGE;
    }
}

