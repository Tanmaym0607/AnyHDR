using System.Buffers.Binary;
using System.Text;
namespace LumaForge.Core;
public enum VideoTransfer { Unknown, Sdr, Pq, Hlg }
public static class VideoMetadata
{
    // Bounded ISO-BMFF metadata reader. No decoding, payload scanning, or external process.
    // Only explicit colr/nclx/nclc transfer metadata is evidence; bit depth and codec are not.
    public static VideoTransfer Read(Stream stream)=>Read(stream,out _);
    public static VideoTransfer Read(Stream stream,out bool hasVideo){
        hasVideo=false;
        bool videoTrack=false;
        if(!stream.CanSeek||!stream.CanRead)return VideoTransfer.Unknown;
        int visited=0;
        VideoTransfer Walk(long start,long end,int depth){
            if(depth>12)return VideoTransfer.Unknown;
            VideoTransfer found=VideoTransfer.Unknown;
            Span<byte> header=stackalloc byte[16];Span<byte> color=stackalloc byte[10];
            for(long position=start;position<=end-8;){
                if(++visited>10000)return VideoTransfer.Unknown;
                stream.Position=position;stream.ReadExactly(header[..8]);
                ulong size=BinaryPrimitives.ReadUInt32BigEndian(header);string type=Encoding.ASCII.GetString(header.Slice(4,4));int headerSize=8;
                if(size==1){if(position>end-16)return VideoTransfer.Unknown;stream.ReadExactly(header[8..16]);size=BinaryPrimitives.ReadUInt64BigEndian(header[8..]);headerSize=16;}
                if(size==0)size=(ulong)(end-position);
                if(size<(ulong)headerSize||size>(ulong)(end-position))return VideoTransfer.Unknown;
                long limit=position+(long)size,payload=position+headerSize;
                if(type=="hdlr"&&limit-payload>=12){
                    stream.Position=payload+8;
                    stream.ReadExactly(header[..4]);
                    videoTrack|=header[..4].SequenceEqual("vide"u8);
                }else if(type=="colr"&&limit-payload>=10){
                    stream.ReadExactly(color);string kind=Encoding.ASCII.GetString(color[..4]);
                    if(kind is "nclx" or "nclc"){
                        int transfer=BinaryPrimitives.ReadUInt16BigEndian(color.Slice(6,2));
                        if(transfer==16)return VideoTransfer.Pq;if(transfer==18)return VideoTransfer.Hlg;
                        if(transfer is 1 or 6 or 13 or 14 or 15)found=VideoTransfer.Sdr;
                    }
                }else{
                    long child=type switch{
                        "moov" or "trak" or "mdia" or "minf" or "stbl"=>payload,
                        "stsd"=>payload+8,
                        "hvc1" or "hev1" or "avc1" or "avc3" or "av01" or "vp09"=>payload+78,
                        _=>limit
                    };
                    if(child<limit){var value=Walk(child,limit,depth+1);if(value is VideoTransfer.Pq or VideoTransfer.Hlg)return value;if(value==VideoTransfer.Sdr)found=value;}
                }
                position=limit;
            }
            return found;
        }
        try{var transfer=Walk(0,stream.Length,0);hasVideo=videoTrack;return transfer;}catch(EndOfStreamException){return VideoTransfer.Unknown;}catch(OverflowException){return VideoTransfer.Unknown;}
    }
}
