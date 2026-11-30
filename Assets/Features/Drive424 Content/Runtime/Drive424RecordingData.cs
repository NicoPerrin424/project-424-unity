using System;
using System.IO;
using System.Text;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Serializable] public sealed class Drive424RecordedDriver
    {
        public string id,accountUid,name,avatar,colourId;
        public bool bot;public int slot;
        public Drive424TrafficDriver Presentation => new Drive424TrafficDriver {
            accountUid=accountUid,displayName=string.IsNullOrWhiteSpace(name)?(bot?"Bot":"Driver"):name,
            avatarUrl=avatar??"",colourId=colourId??"white"
        };
    }
    [Serializable] public sealed class Drive424RecordingActivity {public int second,cars;public float close;}
    [Serializable] public sealed class Drive424RecordingPart
    {
        public string id,sha256;public long startedAt,endedAt;public int bytes,samples;public bool incomplete;
        public Drive424RecordingActivity[] activity;public long[] raceStarts;
    }
    [Serializable] public sealed class Drive424RecordingDay
    {
        public int version,stepSeconds;public long day;public string trackId;public bool complete;
        public Drive424RecordingActivity[] activity;public long[] raceStarts;
        public bool Valid(string track,long selected)
        {
            if(version!=1 || trackId!=track || day!=selected || stepSeconds!=600 || activity==null || activity.Length>144
                || raceStarts==null || raceStarts.Length>288)return false;
            int previous=-1;
            foreach(var point in activity) {
                if(point==null || point.second<=previous || point.second<0 || point.second>=86400 || point.second%600!=0
                    || float.IsNaN(point.close) || float.IsInfinity(point.close) || point.close<0 || point.close>10)return false;
                previous=point.second;
            }
            long last=day-1;
            foreach(long at in raceStarts){if(at<=last || at<day || at>=day+86400000)return false;last=at;}
            return true;
        }
    }
    [Serializable] public sealed class Drive424RecordingIndex
    {
        public int version;public long hour;public string trackId;public Drive424RecordingPart[] parts;
        // Launch-local overview metadata is never treated as a downloadable recording part.
        public Drive424RecordingDay overview;public long[] detailedHours;
        public bool Valid(string track,long at)=>version==1 && trackId==track && hour==at && parts!=null && parts.Length<=120;
    }
    public sealed class Drive424RecordingData
    {
        [Serializable] public sealed class Metadata
        {
            public int version;public string id,trackId;public long startedAt,endedAt;public bool incomplete;
            public Drive424RecordedDriver[] drivers;public Drive424RecordingActivity[] activity;public long[] raceStarts;
        }
        public struct Frame {public long at;public int car;public Drive424PairProtocol.State state;}
        public Metadata Header {get;private set;}
        public Frame[] Frames {get;private set;}
        Drive424RecordingMotion motion;
        public Drive424RecordingMotion Motion=>motion??(motion=new Drive424RecordingMotion(this));
        static Vector3 Vector(BinaryReader reader)=>new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        public static Drive424RecordingData Decode(byte[] bytes,string track)
        {
            if(bytes==null || bytes.Length<10 || bytes.Length>2*1024*1024)throw new InvalidDataException("Recording too large.");
            using(var reader=new BinaryReader(new MemoryStream(bytes),Encoding.UTF8)) {
                if(Encoding.ASCII.GetString(reader.ReadBytes(4))!="D4R1")throw new InvalidDataException("Unsupported recording.");
                uint length=reader.ReadUInt32();if(length>128*1024 || length>bytes.Length-8)throw new InvalidDataException("Invalid recording header.");
                var header=JsonUtility.FromJson<Metadata>(Encoding.UTF8.GetString(reader.ReadBytes((int)length)));
                int remaining=bytes.Length-(int)reader.BaseStream.Position;
                if(header==null || header.version!=1 || header.trackId!=track || header.drivers==null || header.drivers.Length<1
                    || header.drivers.Length>32 || header.endedAt<=header.startedAt || header.endedAt>header.startedAt+60000
                    || remaining%96!=0 || remaining/96<1 || remaining/96>12000)throw new InvalidDataException("Invalid recording.");
                if(header.raceStarts!=null) {
                    if(header.raceStarts.Length>4)throw new InvalidDataException("Invalid race starts.");
                    long previousStart=-1;
                    foreach(long start in header.raceStarts) {
                        if(start<header.startedAt || start>=header.endedAt || start<=previousStart)throw new InvalidDataException("Invalid race starts.");
                        previousStart=start;
                    }
                }
                var frames=new Frame[remaining/96];long previous=header.startedAt;
                for(int i=0;i<frames.Length;i++) {
                    long start=reader.BaseStream.Position;
                    long at=header.startedAt+reader.ReadUInt16();int car=reader.ReadUInt16();
                    var state=new Drive424PairProtocol.State {sequence=reader.ReadUInt32(),sourceTime=reader.ReadDouble(),
                        poseAge=reader.ReadSingle(),simulationRate=reader.ReadSingle(),position=Vector(reader)};
                    state.rotation=new Quaternion(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    state.velocity=Vector(reader);state.angularVelocity=Vector(reader);
                    state.steer=reader.ReadInt16();state.throttle=reader.ReadUInt16();state.brake=reader.ReadUInt16();state.gear=reader.ReadInt16();
                    state.lift=reader.ReadByte()!=0;state.slot=car;state.replayBot=true;state.timed=true;
                    byte botBlend=reader.ReadByte();
                    if(botBlend>1 || botBlend==1 && (car>=header.drivers.Length || !header.drivers[car].bot))
                        throw new InvalidDataException("Invalid recorded bot blend.");
                    state.botBlending=botBlend==1;
                    reader.BaseStream.Position=start+88;state.sentAt=reader.ReadDouble();
                    float norm=Quaternion.Dot(state.rotation,state.rotation);
                    if(car>=header.drivers.Length || at<previous || at>header.endedAt || !Finite(state.position) || !Finite(state.velocity)
                        || !Finite(state.angularVelocity) || state.position.sqrMagnitude>1e12f || state.velocity.sqrMagnitude>22500
                        || state.angularVelocity.sqrMagnitude>900 || !Finite(norm) || Mathf.Abs(norm-1)>.01f
                        || !Finite(state.sourceTime) || state.sourceTime<0 || !Finite(state.poseAge) || state.poseAge<0 || state.poseAge>.25
                        || !Finite(state.simulationRate) || state.simulationRate<=0 || state.simulationRate>2
                        || Math.Abs((int)state.steer)>10000 || state.throttle>10000 || state.brake>10000 || state.gear<0 || state.gear>2)
                        throw new InvalidDataException("Invalid recorded motion.");
                    frames[i]=new Frame {at=at,car=car,state=state};previous=at;
                }
                return new Drive424RecordingData {Header=header,Frames=frames};
            }
        }
        static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        static bool Finite(Vector3 value)=>Finite(value.x)&&Finite(value.y)&&Finite(value.z);
    }
}
