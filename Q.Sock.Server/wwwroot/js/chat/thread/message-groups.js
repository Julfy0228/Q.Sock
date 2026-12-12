export function groupMessages(messages, unreadId, dayLabel) {
    return messages.map((message,index)=>{
        const previous=messages[index-1];
        const day=!previous||dayLabel(previous.sentAtUtc)!==dayLabel(message.sentAtUtc);
        const unread=message.id===unreadId;
        const difference=Date.parse(message.sentAtUtc)-Date.parse(previous?.sentAtUtc);
        const grouped=!day&&!unread&&!message.isSystem&&!previous?.isSystem&&
            !message.replyTo&&!message.forwardedFrom&&!previous?.replyTo&&!previous?.forwardedFrom&&
            previous?.senderId===message.senderId&&difference>=0&&difference<=5*60000;
        return {message,day,unread,grouped};
    });
}
